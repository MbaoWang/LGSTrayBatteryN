using Microsoft.Extensions.Hosting;
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using LGSTrayPrimitives;
using Tommy.Extensions.Configuration;

namespace LGSTrayHID
{
    internal static class GlobalSettings
    {
        public static NativeDeviceManagerSettings settings = new();

        public static int RetryTime => Math.Max(settings.RetryTime, 1);
        public static int PollPeriod => Math.Max(settings.PollPeriod, 1);
    }

    internal class Program
    {
        static async Task Main(string[] args)
        {
            var builder = Host.CreateEmptyApplicationBuilder(null);
            builder.Configuration.AddTomlFile("appsettings.toml");

            GlobalSettings.settings = builder.Configuration.GetSection("Native")
                .Get<NativeDeviceManagerSettings>() ?? GlobalSettings.settings;

            AppDomain.CurrentDomain.UnhandledException += (_, e) => DiagnosticLog.Write($"Crashed: {e.ExceptionObject}");

            bool hasParent = int.TryParse(args.ElementAtOrDefault(0), out int parentPid);
            builder.Services.AddHostedService(_ => new HidppManagerService(parentPid));

            var host = builder.Build();

            _ = Task.Run(async () =>
            {
                if (!hasParent) {
#if DEBUG
                    return; 
#else
                    // Started without a parent, assume invalid.
                    Environment.Exit(0);
#endif
                }

                // Whatever happens in here, do not stay behind without a parent
                try
                {
                    using var parent = Process.GetProcessById(parentPid);
                    await parent.WaitForExitAsync();
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
                {
                    DiagnosticLog.Write($"Parent is already gone: {e.Message}");
                }

                try
                {
                    using CancellationTokenSource cts = new(5000);
                    await host.StopAsync(cts.Token);
                }
                finally
                {
                    Environment.Exit(0);
                }
            });

            await host.RunAsync();
        }
    }
}