using LGSTrayHID.HidApi;
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace LGSTrayHID
{
    /// <summary>
    /// A single HID++ capable USB/bluetooth device. Either a receiver with up to 6 wireless devices behind it, or a
    /// device that is connected directly (charging cable, bluetooth or headset dongles).
    /// </summary>
    public sealed class HidppDevices : IDisposable
    {
        /// <summary>
        /// Addresses the receiver itself, or the device if there is no receiver in between.
        /// </summary>
        private const byte DIRECT_DEVICE_IDX = 0xFF;
        private const byte MAX_RECEIVER_DEVICES = 6;

        private const byte SHORT_REPORT_ID = 0x10;
        private const byte LONG_REPORT_ID = 0x11;
        private const int SHORT_REPORT_LENGTH = 7;
        private const int LONG_REPORT_LENGTH = 20;

        private const byte ERROR_BUSY = 0x08;

        private const int READ_TIMEOUT = 100;
        private const int RESPONSE_TIMEOUT = 500;
        private const int ENDPOINT_SETTLE_TIME = 500;
        private const int ANNOUNCE_TIME = 500;
        private const int MAX_PROBE_DELAY = 30;
        private const int MISSING_DEVICES_PROBE_DELAY = 60;

        private readonly Action<HidppDevices> _onLost;
        private readonly CancellationTokenSource _cts = new();
        private readonly CancellationToken _cancellationToken;

        private readonly ConcurrentDictionary<byte, HidppDevice> _deviceCollection = [];
        private readonly ConcurrentDictionary<string, HidppDevice> _identifiers = [];

        private volatile HidEndpoint? _short;
        private volatile HidEndpoint? _long;
        private bool _started = false;
        private readonly TaskCompletionSource _bothEndpointsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly SemaphoreSlim _requestSemaphore = new(1, 1);
        private readonly Channel<byte[]> _responses = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
        });

        private byte _softwareId = 0x0A;
        private byte _pingPayload = 0x55;

        // Receiver tells about its devices on its own, no need to search for them
        private volatile bool _hasAnnouncedDevices = false;

        private int _disposeCount = 0;
        private int _lostCount = 0;

        public string Key { get; }

        private readonly long _createdAt = Environment.TickCount64;
        public TimeSpan Uptime => TimeSpan.FromMilliseconds(Environment.TickCount64 - _createdAt);

        public HidppDevices(string key, Action<HidppDevices> onLost)
        {
            Key = key;
            _onLost = onLost;
            _cancellationToken = _cts.Token;
        }

        public void Dispose()
        {
            if (Interlocked.Increment(ref _disposeCount) != 1) { return; }

            // Endpoints are closed by their read threads
            _cts.Cancel();

            foreach (var device in _deviceCollection.Values)
            {
                device.OnDisconnected();
            }
        }

        internal bool TryAddEndpoint(HidEndpoint endpoint, HidppMessageType messageType)
        {
            switch (messageType)
            {
                case HidppMessageType.SHORT when _short == null:
                    _short = endpoint;
                    break;
                case HidppMessageType.LONG when _long == null:
                    _long = endpoint;
                    break;
                default:
                    return false;
            }

            new Thread(() => ReadThread(endpoint))
            {
                IsBackground = true,
                Name = $"{messageType} {Key}",
            }.Start();

            if (_short != null && _long != null)
            {
                _bothEndpointsReady.TrySetResult();
            }

            if (!_started)
            {
                _started = true;
                _ = Task.Run(DiscoverDevicesAsync);
            }

            return true;
        }

        public void RequestBatteryUpdates()
        {
            foreach (var device in _deviceCollection.Values)
            {
                device.Wake();
            }
        }

        /// <returns>False if the same physical device is already handled via another index</returns>
        internal bool TryClaimIdentifier(string identifier, HidppDevice device)
        {
            return _identifiers.GetOrAdd(identifier, device) == device;
        }

        #region Incoming messages
        private void ReadThread(HidEndpoint endpoint)
        {
            byte[] buffer = new byte[64];

            try
            {
                while (!_cancellationToken.IsCancellationRequested)
                {
                    int count = endpoint.Read(buffer, READ_TIMEOUT);
                    if (count < 0) { break; }

                    if (count >= SHORT_REPORT_LENGTH)
                    {
                        ProcessMessage(buffer[..count]);
                    }
                }
            }
            catch (Exception e)
            {
                DiagnosticLog.Write($"{Key} read error: {e}");
            }
            finally
            {
                endpoint.Close();
            }

            if (!_cancellationToken.IsCancellationRequested && Interlocked.Increment(ref _lostCount) == 1)
            {
                _onLost(this);
            }
        }

        private static bool IsSameDevice(byte deviceIdx, byte messageDeviceIdx)
        {
            // Some directly connected devices respond as 0x00 to 0xFF
            return messageDeviceIdx == deviceIdx || (deviceIdx == DIRECT_DEVICE_IDX && messageDeviceIdx == 0x00);
        }

        private void ProcessMessage(byte[] message)
        {
            if (message[0] is not (SHORT_REPORT_ID or LONG_REPORT_ID)) { return; }

            byte deviceIdx = message[1];

            if (message[0] == SHORT_REPORT_ID && message[2] == 0x41)
            {
                // Receiver announces a (dis)connected device. This is always a short message, the third byte of a long
                // one is a feature index.
                bool isConnected = (message[4] & 0x40) == 0;
                int wirelessPid = (message[6] << 8) | message[5];
                OnDeviceAnnounced(deviceIdx, isConnected, wirelessPid);
                return;
            }

            Hidpp20 hidpp20 = new(message);
            if (hidpp20.GetSoftwareId() == 0 && hidpp20.GetFeatureIndex() is not (0x8F or 0xFF))
            {
                // Not a reply to anyone, device is reporting a change on its own. E.g. started/stopped charging
                foreach (var device in _deviceCollection.Values)
                {
                    if (IsSameDevice(device.DeviceIdx, deviceIdx))
                    {
                        device.OnEvent(hidpp20);
                    }
                }
            }

            _responses.Writer.TryWrite(message);
        }

        private void OnDeviceAnnounced(byte deviceIdx, bool isConnected, int wirelessPid)
        {
            DiagnosticLog.Write($"{Key} announced device {deviceIdx}, connected: {isConnected}, wpid: {wirelessPid:X04}");

            if (_deviceCollection.TryGetValue(deviceIdx, out var device) && device.WirelessPid is int knownPid && knownPid != wirelessPid)
            {
                // A different device was paired to this slot
                RemoveDevice(device);
            }

            _hasAnnouncedDevices = true;

            // Disconnected devices are added too, they are picked up as soon as they start to respond
            device = AddDevice(deviceIdx);
            device.WirelessPid = wirelessPid;

            if (isConnected)
            {
                device.Wake();
            }
        }
        #endregion

        #region Discovery
        private HidppDevice AddDevice(byte deviceIdx)
        {
            HidppDevice newDevice = new(this, deviceIdx);
            var device = _deviceCollection.GetOrAdd(deviceIdx, newDevice);
            if (device == newDevice)
            {
                device.Start(_cancellationToken);
            }

            return device;
        }

        private void RemoveDevice(HidppDevice device)
        {
            device.Stop();
            _deviceCollection.TryRemove(new(device.DeviceIdx, device));

            foreach (var identifier in _identifiers.Where(x => x.Value == device).ToArray())
            {
                _identifiers.TryRemove(identifier);
            }
        }

        private async Task DiscoverDevicesAsync()
        {
            try
            {
                // Short and long endpoints are reported separately, but some devices only have one of them
                await Task.WhenAny(_bothEndpointsReady.Task, Task.Delay(ENDPOINT_SETTLE_TIME, _cancellationToken));

                for (int attempt = 1; !_cancellationToken.IsCancellationRequested; attempt++)
                {
                    if (await ProbeAsync()) { return; }

                    // A device that has just been plugged in might need a moment until it responds
                    int delay = (attempt <= 5) ? 1 : Math.Min(GlobalSettings.RetryTime * (attempt - 5), MAX_PROBE_DELAY);
                    if (!_deviceCollection.IsEmpty)
                    {
                        // Others might be asleep, and this receiver does not tell when they wake up
                        delay = MISSING_DEVICES_PROBE_DELAY;
                    }

                    DiagnosticLog.Write($"{Key} has {_deviceCollection.Count} responding devices, search again in {delay}s");
                    await Task.Delay(delay * 1000, _cancellationToken);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                DiagnosticLog.Write($"{Key} discovery error: {e}");
            }
        }

        /// <returns>True if there is no need to search for further devices</returns>
        private async Task<bool> ProbeAsync()
        {
            // Only receivers have this register. Ask for it first, a receiver that also responds to HID++ 2.0 requests
            // should not be mistaken for a directly connected device.
            var flags = await RequestReceiverAsync(0x81, 0x00);
            if (flags == null && _deviceCollection.IsEmpty && await TryAddDirectDeviceAsync()) { return true; }

            // Make sure that the receiver notifies us of (dis)connecting devices, without touching the other flags.
            if (flags != null && (flags[5] & 0x01) == 0)
            {
                await RequestReceiverAsync(0x80, 0x00, flags[4], (byte)(flags[5] | 0x01), flags[6]);
            }

            // Force the receiver to announce its devices
            if (await RequestReceiverAsync(0x80, 0x02, 0x02) != null)
            {
                await Task.Delay(ANNOUNCE_TIME, _cancellationToken);
            }

            if (_hasAnnouncedDevices) { return true; }

            // Nothing was announced, try all indices.
            for (byte i = 1; i <= MAX_RECEIVER_DEVICES; i++)
            {
                if (!_deviceCollection.ContainsKey(i) && await PingAsync(i))
                {
                    AddDevice(i);
                }
            }

            if (_deviceCollection.Count >= MAX_RECEIVER_DEVICES) { return true; }

            // Not a receiver after all
            return _deviceCollection.IsEmpty && flags != null && await TryAddDirectDeviceAsync();
        }

        private async Task<bool> TryAddDirectDeviceAsync()
        {
            if (!await PingAsync(DIRECT_DEVICE_IDX)) { return false; }

            DiagnosticLog.Write($"{Key} is a directly connected device");
            AddDevice(DIRECT_DEVICE_IDX);
            return true;
        }
        #endregion

        #region Requests
        private bool Write(byte[] request)
        {
            if (_short?.Write(request) ?? false) { return true; }

            // Any short message can also be sent as a long one
            byte[] longRequest = new byte[LONG_REPORT_LENGTH];
            request.CopyTo(longRequest, 0);
            longRequest[0] = LONG_REPORT_ID;

            return _long?.Write(longRequest) ?? false;
        }

        /// <param name="isResponse">null: unrelated message, false: request failed, true: message is the response</param>
        /// <returns>null if the request failed or timed out</returns>
        private async Task<byte[]?> TransactAsync(byte[] request, Func<byte[], bool?> isResponse)
        {
            // Late responses to a previous request
            while (_responses.Reader.TryRead(out _)) { }

            if (!Write(request)) { return null; }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
            timeoutCts.CancelAfter(RESPONSE_TIMEOUT);

            try
            {
                while (true)
                {
                    var message = await _responses.Reader.ReadAsync(timeoutCts.Token);
                    switch (isResponse(message))
                    {
                        case true: return message;
                        case false: return null;
                    }
                }
            }
            catch (OperationCanceledException) when (!_cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }

        /// <summary>
        /// HID++ 1.0 register access, only understood by receivers
        /// </summary>
        private async Task<byte[]?> RequestReceiverAsync(byte subId, byte address, byte param0 = 0, byte param1 = 0, byte param2 = 0)
        {
            await _requestSemaphore.WaitAsync(_cancellationToken);
            try
            {
                return await TransactAsync(
                    [SHORT_REPORT_ID, DIRECT_DEVICE_IDX, subId, address, param0, param1, param2],
                    message =>
                    {
                        if (!IsSameDevice(DIRECT_DEVICE_IDX, message[1])) { return null; }
                        if (message[2] == subId && message[3] == address) { return true; }
                        // Error response, either from HID++ 1.0 or 2.0
                        if (message[2] is 0x8F or 0xFF && message[3] == subId && message[4] == address) { return false; }
                        return null;
                    }
                );
            }
            finally
            {
                _requestSemaphore.Release();
            }
        }

        /// <summary>
        /// Call a HID++ 2.0 function
        /// </summary>
        public async Task<Hidpp20Result> RequestAsync(byte deviceIdx, byte featureIdx, byte function, byte param0 = 0, byte param1 = 0, byte param2 = 0)
        {
            await _requestSemaphore.WaitAsync(_cancellationToken);
            try
            {
                // Use changing ids to not confuse responses with those of previous requests or of other software
                _softwareId = (byte)((_softwareId >= 0x0F) ? 0x0A : (_softwareId + 1));
                byte functionId = (byte)((function << 4) | _softwareId);

                bool isRefused = false;
                byte[]? response = await TransactAsync(
                    [SHORT_REPORT_ID, deviceIdx, featureIdx, functionId, param0, param1, param2],
                    message =>
                    {
                        if (!IsSameDevice(deviceIdx, message[1])) { return null; }
                        if (message[2] == featureIdx && message[3] == functionId) { return true; }
                        if (message[2] is 0x8F or 0xFF && message[3] == featureIdx && message[4] == functionId)
                        {
                            // 0x8F is from the receiver, the device is not reachable
                            isRefused = message[2] == 0xFF && message[5] != ERROR_BUSY;
                            return false;
                        }
                        return null;
                    }
                );

                return new((response == null) ? null : new Hidpp20(response), isRefused);
            }
            finally
            {
                _requestSemaphore.Release();
            }
        }

        public async Task<bool> PingAsync(byte deviceIdx)
        {
            byte payload = unchecked(++_pingPayload);

            return (await RequestAsync(deviceIdx, 0x00, 0x01, 0x00, 0x00, payload)).Message?.GetParam(2) == payload;
        }
        #endregion
    }
}
