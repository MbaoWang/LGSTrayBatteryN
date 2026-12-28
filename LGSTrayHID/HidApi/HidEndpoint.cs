using static LGSTrayHID.HidApi.HidApi;
using static LGSTrayHID.HidApi.HidApiWinApi;

namespace LGSTrayHID.HidApi
{
    /// <summary>
    /// Owns one hidapi handle. A handle is written to from worker tasks while its read thread is the one closing it, so
    /// both are guarded here: hidapi does not check for NULL/freed handles and would take the whole process down.
    /// </summary>
    internal sealed class HidEndpoint
    {
        private readonly object _lock = new();
        private readonly nint _handle;
        private bool _closed;

        private HidEndpoint(nint handle)
        {
            _handle = handle;
        }

        public static HidEndpoint? Open(string path)
        {
            nint handle = HidOpenPath(path);

            return (handle == IntPtr.Zero) ? null : new(handle);
        }

        public Guid GetContainerId()
        {
            lock (_lock)
            {
                if (_closed) { return Guid.Empty; }

                return (HidWinApiGetContainerId(_handle, out Guid containerId) == 0) ? containerId : Guid.Empty;
            }
        }

        public bool Write(byte[] buffer)
        {
            lock (_lock)
            {
                return !_closed && (HidWrite(_handle, buffer, (nuint)buffer.Length) >= 0);
            }
        }

        /// <summary>
        /// Only to be called from the thread that also calls <see cref="Close"/>.
        /// </summary>
        /// <returns>Bytes read, 0 on timeout, negative on error (device is gone)</returns>
        public int Read(byte[] buffer, int timeout)
        {
            return _closed ? -1 : HidReadTimeOut(_handle, buffer, (nuint)buffer.Length, timeout);
        }

        public void Close()
        {
            lock (_lock)
            {
                if (_closed) { return; }

                _closed = true;
                HidClose(_handle);
            }
        }
    }
}
