using LGSTrayHID.HidApi;
using LGSTrayPrimitives.MessageStructs;
using System.Text.RegularExpressions;
using System.Threading.Channels;

using static LGSTrayHID.HidApi.HidApi;
using static LGSTrayHID.HidApi.HidApiHotPlug;

namespace LGSTrayHID
{
    /// <summary>
    /// Tracks which HID++ capable interfaces are attached. All state is owned by a single loop, hotplug callbacks and
    /// failing devices only post events to it.
    /// </summary>
    public sealed partial class HidppManagerContext
    {
        private const ushort LOGITECH_VID = 0x046D;

        // Hotplug notifications can be missed (e.g. device is briefly not openable, or system resume), so also look
        // for new devices every now and then.
        private static readonly TimeSpan SCAN_PERIOD = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan RESCAN_DELAY = TimeSpan.FromSeconds(1);

        // Container id that windows gives to everything that is not removable from the computer
        private static readonly Guid SYSTEM_CONTAINER_ID = new("00000000-0000-0000-ffff-ffffffffffff");

        public static readonly HidppManagerContext _instance = new();
        public static HidppManagerContext Instance => _instance;

        private abstract record ManagerEvent;
        private sealed record InterfaceArrived(HidInterface Interface) : ManagerEvent;
        private sealed record InterfaceLeft(string Path) : ManagerEvent;
        private sealed record DeviceLost(HidppDevices Device) : ManagerEvent;

        private readonly Channel<ManagerEvent> _events = Channel.CreateUnbounded<ManagerEvent>();
        private readonly Dictionary<string, HidppDevices> _deviceByPath = new(StringComparer.OrdinalIgnoreCase);
        // Interfaces that are not needed because their device already has one of that type
        private readonly Dictionary<string, HidppDevices> _redundantPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, HidppDevices> _deviceByKey = new(StringComparer.OrdinalIgnoreCase);

        private DateTimeOffset _nextScan = DateTimeOffset.MinValue;
        private int _failedScans = 0;

        // Native code holds on to these, they have to be referenced for as long as the callbacks are registered or they
        // get garbage collected and the next hotplug event terminates the process.
        private readonly HidApiHotPlugEventCallbackFn _arrivedCallback;
        private readonly HidApiHotPlugEventCallbackFn _leftCallback;

        public delegate void HidppDeviceEventHandler(IPCMessageType messageType, IPCMessage message);

        public event HidppDeviceEventHandler? HidppDeviceEvent;

        private unsafe HidppManagerContext()
        {
            _arrivedCallback = OnInterfaceArrived;
            _leftCallback = OnInterfaceLeft;
        }

        static HidppManagerContext()
        {
            _ = HidInit();
        }

        public void SignalDeviceEvent(IPCMessageType messageType, IPCMessage message)
        {
            HidppDeviceEvent?.Invoke(messageType, message);
        }

        // hidapi callbacks, runs on a hidapi/system thread. No hidapi calls allowed in here.
        private unsafe int OnInterfaceArrived(HidHotPlugCallbackHandle _, HidDeviceInfo* device, HidApiHotPlugEvent __, nint ___)
        {
            _events.Writer.TryWrite(new InterfaceArrived(HidInterface.FromNative(in *device)));
            return 0;
        }

        private unsafe int OnInterfaceLeft(HidHotPlugCallbackHandle _, HidDeviceInfo* device, HidApiHotPlugEvent __, nint ___)
        {
            _events.Writer.TryWrite(new InterfaceLeft((*device).GetPath()));
            return 0;
        }

        public void Start(CancellationToken cancellationToken)
        {
            unsafe
            {
                int arrivedRet = HidHotplugRegisterCallback(LOGITECH_VID, 0x00, HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_ARRIVED, HidApiHotPlugFlag.HID_API_HOTPLUG_ENUMERATE, _arrivedCallback, IntPtr.Zero, (int*)IntPtr.Zero);
                int leftRet = HidHotplugRegisterCallback(LOGITECH_VID, 0x00, HidApiHotPlugEvent.HID_API_HOTPLUG_EVENT_DEVICE_LEFT, HidApiHotPlugFlag.NONE, _leftCallback, IntPtr.Zero, (int*)IntPtr.Zero);
                DiagnosticLog.Write($"Started, hidapi {HidVersion()}, hotplug: {(arrivedRet == 0 && leftRet == 0 ? "ok" : "failed")}");
            }

            _ = Task.Run(() => RunAsync(cancellationToken), CancellationToken.None);
        }

        private async Task RunAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    while (_events.Reader.TryRead(out var managerEvent))
                    {
                        HandleEvent(managerEvent);
                    }

                    if (DateTimeOffset.UtcNow >= _nextScan)
                    {
                        Scan();
                    }

                    await WaitForEvent(_nextScan - DateTimeOffset.UtcNow, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
                catch (Exception e)
                {
                    // One misbehaving device should never stop the others from being detected
                    DiagnosticLog.Write($"Device manager error: {e}");
                    await Task.Delay(RESCAN_DELAY, CancellationToken.None);
                }
            }

            foreach (var device in _deviceByKey.Values)
            {
                device.Dispose();
            }
        }

        private async Task WaitForEvent(TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (timeout <= TimeSpan.Zero) { return; }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);

            try
            {
                await _events.Reader.WaitToReadAsync(cts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        }

        private void HandleEvent(ManagerEvent managerEvent)
        {
            switch (managerEvent)
            {
                case InterfaceArrived { Interface: var hidInterface }:
                    _failedScans = 0;
                    if (!TryOpen(hidInterface))
                    {
                        ScheduleRescan();
                    }
                    break;

                case InterfaceLeft { Path: var path }:
                    _redundantPaths.Remove(path);
                    if (_deviceByPath.TryGetValue(path, out var leftDevice))
                    {
                        RemoveDevice(leftDevice);
                    }
                    break;

                case DeviceLost { Device: var lostDevice }:
                    if (_deviceByPath.ContainsValue(lostDevice))
                    {
                        RemoveDevice(lostDevice);
                    }
                    break;
            }
        }

        private void ScheduleRescan()
        {
            // 1s, 2s, 4s ... up to the normal scan period
            var delay = RESCAN_DELAY * Math.Pow(2, Math.Min(_failedScans, 6));
            _failedScans++;

            var rescanAt = DateTimeOffset.UtcNow + ((delay < SCAN_PERIOD) ? delay : SCAN_PERIOD);
            if (rescanAt < _nextScan)
            {
                _nextScan = rescanAt;
            }
        }

        private void Scan()
        {
            _nextScan = DateTimeOffset.UtcNow + SCAN_PERIOD;

            // Only looks for new interfaces. Removal is detected by read errors, a failed enumeration should not drop
            // devices that are still working.
            bool success = true;
            foreach (var hidInterface in Enumerate())
            {
                success &= TryOpen(hidInterface);
            }

            if (!success)
            {
                ScheduleRescan();
            }
        }

        private static unsafe List<HidInterface> Enumerate()
        {
            List<HidInterface> interfaces = [];

            var head = HidEnumerate(LOGITECH_VID, 0x00);
            for (var device = head; device != null; device = device->Next)
            {
                interfaces.Add(HidInterface.FromNative(in *device));
            }
            HidFreeEnumeration(head);

            return interfaces;
        }

        /// <returns>False if the interface should be tried again later</returns>
        private bool TryOpen(HidInterface hidInterface)
        {
            if (hidInterface.MessageType is not (HidppMessageType.SHORT or HidppMessageType.LONG)) { return true; }
            if (_deviceByPath.ContainsKey(hidInterface.Path) || _redundantPaths.ContainsKey(hidInterface.Path)) { return true; }

            var endpoint = HidEndpoint.Open(hidInterface.Path);
            if (endpoint == null)
            {
                DiagnosticLog.Write($"Failed to open {hidInterface.Path}");
                return false;
            }

            string key = GetDeviceKey(hidInterface, endpoint.GetContainerId());
            if (!_deviceByKey.TryGetValue(key, out var device))
            {
                device = new(key, x => _events.Writer.TryWrite(new DeviceLost(x)));
                _deviceByKey[key] = device;
            }

            if (!device.TryAddEndpoint(endpoint, hidInterface.MessageType))
            {
                DiagnosticLog.Write($"{key} already has a {hidInterface.MessageType} endpoint, ignoring {hidInterface.Path}");
                endpoint.Close();
                _redundantPaths[hidInterface.Path] = device;
                return true;
            }

            DiagnosticLog.Write($"Opened {hidInterface.MessageType} {hidInterface.Path} as {key}");
            _deviceByPath[hidInterface.Path] = device;
            return true;
        }

        [GeneratedRegex(@"&col[0-9a-f]+|&[0-9a-f]+#\{[^}]*\}$", RegexOptions.IgnoreCase)]
        private static partial Regex CollectionSuffixRegex();

        /// <summary>
        /// Short and long HID++ messages are separate interfaces, find out which ones belong to the same device
        /// </summary>
        private static string GetDeviceKey(HidInterface hidInterface, Guid containerId)
        {
            if (containerId == Guid.Empty || containerId == SYSTEM_CONTAINER_ID)
            {
                // Not unique to the device, use the parts of the path that are common to all collections instead.
                // \\?\hid#vid_046d&pid_c088&mi_02&col01#8&2b1c3a&0&0000#{...}
                return CollectionSuffixRegex().Replace(hidInterface.Path, string.Empty);
            }

            return $"{containerId}-{hidInterface.ProductId:X04}";
        }

        private void RemoveDevice(HidppDevices device)
        {
            DiagnosticLog.Write($"Removed {device.Key}");

            _deviceByKey.Remove(device.Key);
            foreach (var paths in new[] { _deviceByPath, _redundantPaths })
            {
                foreach (var path in paths.Where(x => x.Value == device).Select(x => x.Key).ToArray())
                {
                    paths.Remove(path);
                }
            }

            device.Dispose();

            // Parts of it could still be attached, e.g. handles are invalid after system resume
            ScheduleRescan();

            // An unplugged charging cable means that the same device is about to come back via its receiver
            foreach (var otherDevice in _deviceByKey.Values)
            {
                otherDevice.RequestBatteryUpdates();
            }
        }
    }
}
