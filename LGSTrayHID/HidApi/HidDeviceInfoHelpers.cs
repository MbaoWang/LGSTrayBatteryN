using System.Runtime.InteropServices;

namespace LGSTrayHID.HidApi
{
    public enum HidppMessageType : short
    {
        NONE = 0,
        SHORT,
        LONG,
        VERY_LONG
    }

    /// <summary>
    /// Managed copy of the parts of a <see cref="HidDeviceInfo"/> we need. The native struct (and its strings) are
    /// owned by hidapi and must not be kept past the callback/enumeration that handed them out.
    /// </summary>
    internal sealed record HidInterface(string Path, ushort ProductId, HidppMessageType MessageType)
    {
        public static HidInterface FromNative(in HidDeviceInfo info) =>
            new(info.GetPath(), info.ProductId, info.GetHidppMessageType());
    }

    internal static class HidDeviceInfoHelpers
    {
        internal static unsafe string GetPath(in this HidDeviceInfo deviceInfo)
        {
            return Marshal.PtrToStringUTF8((nint)deviceInfo.Path) ?? string.Empty;
        }

        internal static HidppMessageType GetHidppMessageType(in this HidDeviceInfo deviceInfo)
        {
            if ((deviceInfo.UsagePage & 0xFF00) != 0xFF00)
            {
                return HidppMessageType.NONE;
            }

            // On page 0xFF43 (headsets, bluetooth and most recent wired devices) the high byte of the usage is a mask of
            // the supported reports and only the low byte identifies this one, e.g. 0x0202 and 0x0602 are both "long".
            int usage = (deviceInfo.UsagePage == 0xFF43) ? (deviceInfo.Usage & 0x00FF) : deviceInfo.Usage;

            return usage switch
            {
                0x0001 => HidppMessageType.SHORT,
                0x0002 => HidppMessageType.LONG,
                _ => HidppMessageType.NONE,
            };
        }
    }
}
