using LGSTrayPrimitives.IPC;
using LGSTrayPrimitives.MessageStructs;
using Microsoft.Extensions.Hosting;
using System.Threading.Channels;

namespace LGSTrayHID
{
    /// <summary>
    /// Forwards all device events to the UI
    /// </summary>
    public class HidppManagerService : BackgroundService
    {
        private readonly int _uiProcessId;
        private readonly Channel<IPCMessage> _messages = Channel.CreateUnbounded<IPCMessage>();

        public HidppManagerService(int uiProcessId)
        {
            _uiProcessId = uiProcessId;

            HidppManagerContext.Instance.HidppDeviceEvent += (_, message) => _messages.Writer.TryWrite(message);
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            HidppManagerContext.Instance.Start(stoppingToken);

            Stream? pipe = null;
            try
            {
                await foreach (var message in _messages.Reader.ReadAllAsync(stoppingToken))
                {
                    while (true)
                    {
                        try
                        {
                            pipe ??= await DevicePipe.ConnectAsync(_uiProcessId, stoppingToken);
                            await DevicePipe.WriteAsync(pipe, message, stoppingToken);
                            break;
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                        {
                            DiagnosticLog.Write($"Lost connection to UI: {e.Message}");
                            pipe?.Dispose();
                            pipe = null;
                            await Task.Delay(1000, stoppingToken);
                        }
                    }
                }
            }
            finally
            {
                pipe?.Dispose();
            }
        }
    }
}
