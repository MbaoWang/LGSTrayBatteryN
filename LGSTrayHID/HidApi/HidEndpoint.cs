using static LGSTrayHID.HidApi.HidApi;
using static LGSTrayHID.HidApi.HidApiWinApi;

namespace LGSTrayHID.HidApi
{
    /// <summary>
    /// Owns an opened HID interface.
    /// </summary>
    /// <remarks>
    /// Uses separate handles for reading and writing. Each hidapi handle stores its last error, which is freed without
    /// any locking at the start of both hid_read_timeout and hid_write, so sharing one between two threads can corrupt
    /// the heap. A common lock is no alternative: the read thread waits in hidapi for nearly all of the time.
    /// </remarks>
    internal sealed class HidEndpoint
    {
        // Only used by the read thread, which is also the one to close it
        private readonly nint _readHandle;

        // hidapi does not check for freed handles, so do not write while/after the read thread closes the endpoint
        private readonly object _writeLock = new();
        private readonly nint _writeHandle;
        private bool _closed;

        private HidEndpoint(nint readHandle, nint writeHandle)
        {
            _readHandle = readHandle;
            _writeHandle = writeHandle;
        }

        public static HidEndpoint? Open(string path)
        {
            nint readHandle = HidOpenPath(path);
            if (readHandle == IntPtr.Zero) { return null; }

            nint writeHandle = HidOpenPath(path);
            if (writeHandle == IntPtr.Zero)
            {
                HidClose(readHandle);
                return null;
            }

            return new(readHandle, writeHandle);
        }

        public Guid GetContainerId()
        {
            lock (_writeLock)
            {
                if (_closed) { return Guid.Empty; }

                return (HidWinApiGetContainerId(_writeHandle, out Guid containerId) == 0) ? containerId : Guid.Empty;
            }
        }

        public bool Write(byte[] buffer)
        {
            lock (_writeLock)
            {
                return !_closed && (HidWrite(_writeHandle, buffer, (nuint)buffer.Length) >= 0);
            }
        }

        /// <summary>
        /// Only to be called from the thread that also calls <see cref="Close"/>.
        /// </summary>
        /// <returns>Bytes read, 0 on timeout, negative on error (device is gone)</returns>
        public int Read(byte[] buffer, int timeout)
        {
            return _closed ? -1 : HidReadTimeOut(_readHandle, buffer, (nuint)buffer.Length, timeout);
        }

        public void Close()
        {
            lock (_writeLock)
            {
                if (_closed) { return; }

                _closed = true;
                HidClose(_writeHandle);
                HidClose(_readHandle);
            }
        }
    }
}
