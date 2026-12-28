using LGSTrayPrimitives.IPC;
using LGSTrayPrimitives.MessageStructs;
using MessagePipe;
using Microsoft.Extensions.Hosting;
using System.ComponentModel;
using System.Diagnostics;

namespace LGSTrayCore.Managers
{
    public class LGSTrayHIDManager : IDeviceManager, IHostedService, IDisposable
    {
        #region IDisposable
        private bool disposedValue;

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _cts.Cancel();
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~LGSTrayHIDDaemon()
        // {
        //     // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        //     Dispose(disposing: false);
        // }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
        #endregion

        private readonly CancellationTokenSource _cts = new();

        private const int FAST_FAIL_SECONDS = 20;
        private const int MAX_RESTART_DELAY = 60;

        private readonly object _restartLock = new();
        private CancellationTokenSource? _restartCts;

        private readonly IPublisher<IPCMessage> _deviceEventBus;

        public LGSTrayHIDManager(IPublisher<IPCMessage> deviceEventBus)
        {
            _deviceEventBus = deviceEventBus;
        }

        private static async Task RunDaemon(CancellationToken cancellationToken)
        {
            using Process proc = new();
            proc.StartInfo = new()
            {
                RedirectStandardError = false,
                RedirectStandardInput = false,
                RedirectStandardOutput = false,
                FileName = Path.Combine(AppContext.BaseDirectory, "LGSTrayHID.exe"),
                Arguments = Environment.ProcessId.ToString(),
                UseShellExecute = true,
                CreateNoWindow = true
            };

            try
            {
                proc.Start();
            }
            catch (Win32Exception e)
            {
                Debug.WriteLine($"Failed to start LGSTrayHID: {e.Message}");
                return;
            }

            try
            {
                await proc.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    proc.Kill();
                    await proc.WaitForExitAsync(CancellationToken.None);
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    // Exited on its own in the meantime
                }
            }
        }

        private async Task DaemonLoop()
        {
            int fastFailCount = 0;

            while (!_cts.IsCancellationRequested)
            {
                using var restartCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                lock (_restartLock) { _restartCts = restartCts; }

                try
                {
                    var runtime = Stopwatch.StartNew();
                    await RunDaemon(restartCts.Token);

                    // Never give up, or the devices are gone until the user restarts the app. Just slow down.
                    fastFailCount = (runtime.Elapsed.TotalSeconds < FAST_FAIL_SECONDS) ? (fastFailCount + 1) : 0;
                    int delay = Math.Min(1 << Math.Min(fastFailCount, 6), MAX_RESTART_DELAY);

                    await Task.Delay(TimeSpan.FromSeconds(delay), restartCts.Token);
                }
                catch (OperationCanceledException)
                {
                    // Restart requested by user
                    fastFailCount = 0;
                }
                finally
                {
                    lock (_restartLock) { _restartCts = null; }
                }
            }
        }

        private async Task ReceiveLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await DevicePipe.RunServerAsync(Environment.ProcessId, x => _deviceEventBus.Publish(x), _cts.Token);
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    Debug.WriteLine($"Failed to receive device events: {e}");
                    await Task.Delay(1000, _cts.Token).ContinueWith(_ => { }, TaskScheduler.Default);
                }
            }
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _ = Task.Run(ReceiveLoop, CancellationToken.None);
            _ = Task.Run(DaemonLoop, CancellationToken.None);

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _cts.Cancel();

            return Task.CompletedTask;
        }

        public void RediscoverDevices()
        {
            lock (_restartLock) { _restartCts?.Cancel(); }
        }
    }
}
