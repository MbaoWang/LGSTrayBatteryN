using LGSTrayHID.Features;
using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using System.Text;
using System.Threading.Channels;

namespace LGSTrayHID
{
    /// <summary>
    /// A mouse/keyboard/headset, reachable at a device index of its parent.
    /// </summary>
    public class HidppDevice
    {
        private const int REQUEST_ATTEMPTS = 3;
        private const int SETTLE_TIME = 500;
        // The device is powered externally, no need to be conservative with polls
        private const int MAX_CHARGING_POLL_PERIOD = 60;

        private enum InitResult
        {
            READY,
            NOT_RESPONDING,
            IGNORED,
        }

        private Func<HidppDevice, Task<BatteryUpdateReturn?>>? _getBatteryAsync;
        private int _batteryFeatureIdx = -1;

        public string DeviceName { get; private set; } = string.Empty;
        public int DeviceType { get; private set; } = 3;
        public string Identifier { get; private set; } = string.Empty;

        private BatteryUpdateReturn? _lastBattery;

        private readonly HidppDevices _parent;

        private readonly byte _deviceIdx;
        public byte DeviceIdx => _deviceIdx;

        public int? WirelessPid { get; set; }

        private CancellationTokenSource? _cts;
        private readonly Channel<bool> _wakeSignal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
        });

        public HidppDevice(HidppDevices parent, byte deviceIdx)
        {
            _parent = parent;
            _deviceIdx = deviceIdx;
        }

        public void Start(CancellationToken cancellationToken)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _cts.Token;
            _ = Task.Run(() => RunAsync(token), CancellationToken.None);
        }

        public void Stop()
        {
            _cts?.Cancel();
        }

        /// <summary>
        /// Device might have just become available or changed its state, don't wait for the next scheduled poll
        /// </summary>
        public void Wake()
        {
            _wakeSignal.Writer.TryWrite(true);
        }

        public void OnEvent(Hidpp20 message)
        {
            if (message.GetFeatureIndex() == _batteryFeatureIdx)
            {
                Wake();
            }
        }

        /// <summary>
        /// The USB device is gone, whatever charged the device via this connection no longer does so.
        /// </summary>
        public void OnDisconnected()
        {
            if (_lastBattery is not { status: not PowerSupplyStatus.POWER_SUPPLY_STATUS_DISCHARGING } battery) { return; }

            PublishBattery(new(battery.batteryPercentage, PowerSupplyStatus.POWER_SUPPLY_STATUS_UNKNOWN, battery.batteryMVolt));
        }

        private async Task RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                while (true)
                {
                    var result = await InitAsync();
                    if (result == InitResult.IGNORED) { return; }
                    if (result == InitResult.READY) { break; }

                    await WaitAsync(GlobalSettings.RetryTime, cancellationToken);
                }

                HidppManagerContext.Instance.SignalDeviceEvent(
                    IPCMessageType.INIT,
                    new InitMessage(Identifier, DeviceName, _getBatteryAsync != null, (DeviceType)DeviceType)
                );

                if (_getBatteryAsync == null) { return; }

                while (true)
                {
                    var battery = await _getBatteryAsync(this);
                    cancellationToken.ThrowIfCancellationRequested();

                    if (battery is BatteryUpdateReturn value)
                    {
                        // Always publish, even without a change. If a device was connected via cable in the meantime, then
                        // the last known state of this connection is not the one that is displayed.
                        PublishBattery(value);
                    }

                    await WaitAsync(battery?.status switch
                    {
                        null => GlobalSettings.RetryTime,
                        PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING => Math.Min(GlobalSettings.PollPeriod, MAX_CHARGING_POLL_PERIOD),
                        _ => GlobalSettings.PollPeriod,
                    }, cancellationToken);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                DiagnosticLog.Write($"{_parent.Key}/{_deviceIdx} error: {e}");
            }
        }

        private async Task WaitAsync(int seconds, CancellationToken cancellationToken)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(seconds));

            try
            {
                await _wakeSignal.Reader.ReadAsync(cts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return;
            }

            // Devices are not immediately responsive after connecting. Also limits the rate of updates.
            await Task.Delay(SETTLE_TIME, cancellationToken);
        }

        private void PublishBattery(BatteryUpdateReturn battery)
        {
            _lastBattery = battery;
            DiagnosticLog.Write($"{_parent.Key}/{_deviceIdx} {DeviceName}: {battery.batteryPercentage}% {battery.batteryMVolt}mV {battery.status}");

            HidppManagerContext.Instance.SignalDeviceEvent(
                IPCMessageType.UPDATE,
                new UpdateMessage(Identifier, battery.batteryPercentage, battery.status, battery.batteryMVolt, DateTimeOffset.Now)
            );
        }

        public async Task<Hidpp20?> RequestAsync(byte featureIdx, byte function, byte param0 = 0, byte param1 = 0, byte param2 = 0)
        {
            for (int i = 0; i < REQUEST_ATTEMPTS; i++)
            {
                var ret = await _parent.RequestAsync(_deviceIdx, featureIdx, function, param0, param1, param2);
                if (ret != null) { return ret; }
            }

            return null;
        }

        /// <summary>
        /// Read the battery feature that was found during init
        /// </summary>
        public Task<Hidpp20?> RequestBatteryAsync(byte function) => RequestAsync((byte)_batteryFeatureIdx, function);

        /// <returns>0 if the feature is not supported, null if the device did not respond</returns>
        private async Task<byte?> GetFeatureIdxAsync(ushort featureId)
        {
            return (await RequestAsync(0x00, 0x00, (byte)(featureId >> 8), (byte)featureId))?.GetParam(0);
        }

        private async Task<InitResult> InitAsync()
        {
            if (!await _parent.PingAsync(_deviceIdx)) { return InitResult.NOT_RESPONDING; }

            // Device name
            if (await GetFeatureIdxAsync(0x0005) is not byte nameIdx) { return InitResult.NOT_RESPONDING; }
            if (nameIdx == 0)
            {
                DiagnosticLog.Write($"{_parent.Key}/{_deviceIdx} has no device name, ignored");
                return InitResult.IGNORED;
            }

            if (await GetNameAsync(nameIdx) is not string name) { return InitResult.NOT_RESPONDING; }
            DeviceName = name;

            if (GlobalSettings.settings.DisabledDevices.Any(x => !string.IsNullOrEmpty(x) && DeviceName.Contains(x)))
            {
                DiagnosticLog.Write($"{DeviceName} is marked as disabled");
                return InitResult.IGNORED;
            }

            if (await RequestAsync(nameIdx, 0x02) is not Hidpp20 deviceType) { return InitResult.NOT_RESPONDING; }
            DeviceType = deviceType.GetParam(0);

            // Unique id, is the same for all kinds of connections
            if (await GetFeatureIdxAsync(0x0003) is not byte infoIdx) { return InitResult.NOT_RESPONDING; }
            if (infoIdx != 0)
            {
                if (await GetUniqueIdAsync(infoIdx) is not string identifier) { return InitResult.NOT_RESPONDING; }
                Identifier = identifier;
            }
            else
            {
                Identifier = GetNameHash(DeviceName);
            }

            if (!_parent.TryClaimIdentifier(Identifier, this))
            {
                // Some devices respond to all indices when connected by cable
                DiagnosticLog.Write($"{_parent.Key}/{_deviceIdx} is a duplicate of {Identifier}, ignored");
                return InitResult.IGNORED;
            }

            (ushort, Func<HidppDevice, Task<BatteryUpdateReturn?>>)[] batteryFeatures = [
                (0x1000, Battery1000.GetBatteryAsync),
                (0x1001, Battery1001.GetBatteryAsync),
                (0x1004, Battery1004.GetBatteryAsync),
            ];

            foreach (var (featureId, getBatteryAsync) in batteryFeatures)
            {
                if (await GetFeatureIdxAsync(featureId) is not byte batteryIdx) { return InitResult.NOT_RESPONDING; }
                if (batteryIdx == 0) { continue; }

                DiagnosticLog.Write($"{DeviceName} uses battery feature 0x{featureId:X04}");
                _batteryFeatureIdx = batteryIdx;
                _getBatteryAsync = getBatteryAsync;
                break;
            }

            DiagnosticLog.Write($"{_parent.Key}/{_deviceIdx} {DeviceName} ({Identifier}) ready, has battery: {_getBatteryAsync != null}");
            return InitResult.READY;
        }

        private async Task<string?> GetNameAsync(byte featureIdx)
        {
            if (await RequestAsync(featureIdx, 0x00) is not Hidpp20 ret) { return null; }
            int nameLength = ret.GetParam(0);

            List<byte> name = [];
            while (name.Count < nameLength)
            {
                if (await RequestAsync(featureIdx, 0x01, (byte)name.Count) is not Hidpp20 part) { return null; }
                name.AddRange(part.GetParams().ToArray());
            }

            return Encoding.UTF8.GetString(name.Take(nameLength).ToArray()).TrimEnd('\0');
        }

        private async Task<string?> GetUniqueIdAsync(byte featureIdx)
        {
            if (await RequestAsync(featureIdx, 0x00) is not Hidpp20 ret) { return null; }

            byte[] info = ret.GetParams().ToArray();
            if (info.Length < 15) { return GetNameHash(DeviceName); }

            bool serialNumberSupported = (info[14] & 0x1) == 0x1;
            if (serialNumberSupported
                && await RequestAsync(featureIdx, 0x02) is Hidpp20 serial
                && serial.GetParams().Length >= 11)
            {
                return Convert.ToHexString(serial.GetParams()[..11]);
            }

            return $"{Convert.ToHexString(info, 1, 4)}-{Convert.ToHexString(info, 7, 5)}";
        }

        /// <summary>
        /// FNV-1a, <see cref="string.GetHashCode()"/> is different for each run and can't be used to remember a device
        /// </summary>
        private static string GetNameHash(string name)
        {
            uint hash = 2166136261;
            foreach (byte b in Encoding.UTF8.GetBytes(name))
            {
                hash = unchecked((hash ^ b) * 16777619);
            }

            return $"{hash:X08}";
        }
    }
}
