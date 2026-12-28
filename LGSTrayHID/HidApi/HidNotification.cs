using System.Runtime.InteropServices;

namespace LGSTrayHID.HidApi
{
    /// <summary>
    /// Tells when HID interfaces are plugged in or removed, hidapi itself has no support for that.
    /// </summary>
    internal static unsafe partial class HidNotification
    {
        private const uint CR_SUCCESS = 0;
        private const uint CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE = 0;
        private const uint CM_NOTIFY_ACTION_DEVICEINTERFACEARRIVAL = 0;
        private const uint CM_NOTIFY_ACTION_DEVICEINTERFACEREMOVAL = 1;

        private static readonly Guid GUID_DEVINTERFACE_HID = new("4D1E55B2-F16F-11CF-88CB-001111000030");

        // CM_NOTIFY_FILTER, the size includes the largest member of its union (WCHAR InstanceId[200])
        [StructLayout(LayoutKind.Sequential, Size = 416)]
        private struct NotifyFilter
        {
            public uint Size;
            public uint Flags;
            public uint FilterType;
            public uint Reserved;
            public Guid ClassGuid;
        }

        // CM_NOTIFY_EVENT_DATA for device interfaces
        [StructLayout(LayoutKind.Sequential)]
        private struct NotifyEventData
        {
            public uint FilterType;
            public uint Reserved;
            public Guid ClassGuid;
            public char SymbolicLink; // First character of a null terminated string
        }

        private static Action<string>? _onArrived;
        private static Action<string>? _onLeft;

        [LibraryImport("cfgmgr32", EntryPoint = "CM_Register_Notification")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static partial uint RegisterNotification(
            NotifyFilter* filter,
            nint context,
            delegate* unmanaged<nint, nint, uint, NotifyEventData*, uint, uint> callback,
            nint* notifyContext
        );

        /// <summary>
        /// Registers for the lifetime of the process.
        /// </summary>
        /// <param name="onArrived">Called with the path of the interface, from a thread of the system</param>
        /// <param name="onLeft">Called with the path of the interface, from a thread of the system</param>
        public static bool Register(Action<string> onArrived, Action<string> onLeft)
        {
            _onArrived = onArrived;
            _onLeft = onLeft;

            NotifyFilter filter = new()
            {
                Size = (uint)sizeof(NotifyFilter),
                FilterType = CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE,
                ClassGuid = GUID_DEVINTERFACE_HID,
            };
            nint notifyContext;

            try
            {
                return RegisterNotification(&filter, IntPtr.Zero, &OnNotification, &notifyContext) == CR_SUCCESS;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                // Not available before windows 8
                return false;
            }
        }

        [UnmanagedCallersOnly]
        private static uint OnNotification(nint notifyContext, nint context, uint action, NotifyEventData* eventData, uint eventDataSize)
        {
            // An exception must not get back to the native caller, it would end the process
            try
            {
                if (eventData == null || eventDataSize < sizeof(NotifyEventData)) { return 0; }
                if (eventData->FilterType != CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE) { return 0; }

                string path = new(&eventData->SymbolicLink);
                switch (action)
                {
                    case CM_NOTIFY_ACTION_DEVICEINTERFACEARRIVAL:
                        _onArrived?.Invoke(path);
                        break;
                    case CM_NOTIFY_ACTION_DEVICEINTERFACEREMOVAL:
                        _onLeft?.Invoke(path);
                        break;
                }
            }
            catch (Exception e)
            {
                DiagnosticLog.Write($"Failed to handle a device notification: {e}");
            }

            return 0;
        }
    }
}
