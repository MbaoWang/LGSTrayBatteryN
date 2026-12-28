using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using MessagePipe;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.RegularExpressions;
using Websocket.Client;

namespace LGSTrayCore.Managers
{
    file struct GHUBMsg
    {
        public string MsgId { get; set; }
        public string Verb { get; set; }
        public string Path { get; set; }
        public string Origin { get; set; }
        public JObject Result { get; set; }
        public JObject Payload { get; set; }

        public static GHUBMsg DeserializeJson(string json)
        {
            return JsonConvert.DeserializeObject<GHUBMsg>(json);
        }
    }

    public partial class GHubManager : IDeviceManager, IHostedService, IDisposable
    {
        #region IDisposable
        private bool disposedValue;

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _ws?.Dispose();
                    _ws = null;
                }

                // TODO: free unmanaged resources (unmanaged objects) and override finalizer
                // TODO: set large fields to null
                disposedValue = true;
            }
        }

        // // TODO: override finalizer only if 'Dispose(bool disposing)' has code to free unmanaged resources
        // ~GHubManager()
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

        private static readonly TimeSpan RECONNECT_TIMEOUT = TimeSpan.FromSeconds(5);
        private const string WEBSOCKET_SERVER = "ws://localhost:9010";

        [GeneratedRegex(@"\/battery\/dev[0-9a-zA-Z]+\/state")]
        private static partial Regex BatteryDeviceStateRegex();

        private readonly IPublisher<IPCMessage> _deviceEventBus;

        protected WebsocketClient? _ws;

        public GHubManager(IPublisher<IPCMessage> deviceEventBus)
        {
            _deviceEventBus = deviceEventBus;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            var url = new Uri(WEBSOCKET_SERVER);

            var factory = new Func<ClientWebSocket>(() =>
            {
                var client = new ClientWebSocket();
                client.Options.UseDefaultCredentials = false;
                client.Options.SetRequestHeader("Origin", "file://");
                client.Options.SetRequestHeader("Pragma", "no-cache");
                client.Options.SetRequestHeader("Cache-Control", "no-cache");
                client.Options.SetRequestHeader("Sec-WebSocket-Extensions", "permessage-deflate; client_max_window_bits");
                client.Options.SetRequestHeader("Sec-WebSocket-Protocol", "json");
                client.Options.AddSubProtocol("json");
                return client;
            });

            var ws = new WebsocketClient(url, factory)
            {
                // Keep trying, G Hub could be started or updated later on
                ErrorReconnectTimeout = RECONNECT_TIMEOUT,
                ReconnectTimeout = null,
            };
            ws.MessageReceived.Subscribe(ParseSocketMsg);
            // Also triggers for the initial connection. Subscriptions are lost with the connection.
            ws.ReconnectionHappened.Subscribe(_ => SubscribeEvents(ws));
            _ws = ws;

            Debug.WriteLine($"Trying to connect to LGHUB_agent, at {url}");

            // Only completes once connected, do not block the startup if G Hub is not running
            _ = Task.Run(async () =>
            {
                try
                {
                    await ws.Start();
                }
                catch (Exception e)
                {
                    Debug.WriteLine($"Failed to connect to LGHUB_agent: {e.Message}");
                }
            }, CancellationToken.None);

            return Task.CompletedTask;
        }

        private void SubscribeEvents(WebsocketClient ws)
        {
            Debug.WriteLine($"Connected to LGHUB_agent");

            foreach (var path in new[] { "/devices/state/changed", "/battery/state/changed" })
            {
                ws.Send(JsonConvert.SerializeObject(new
                {
                    msgId = "",
                    verb = "SUBSCRIBE",
                    path
                }));
            }

            LoadDevices(ws);
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _ws?.Dispose();

            return Task.CompletedTask;
        }

        private static void LoadDevices(WebsocketClient? ws)
        {
            ws?.Send(JsonConvert.SerializeObject(new
            {
                msgId = "",
                verb = "GET",
                path = "/devices/list"
            }));
        }

        protected void ParseSocketMsg(ResponseMessage msg)
        {
            try
            {
                GHUBMsg ghubmsg = GHUBMsg.DeserializeJson(msg.Text ?? string.Empty);

                switch (ghubmsg.Path)
                {
                    case null:
                        break;
                    case "/devices/list":
                        LoadDevices(ghubmsg.Payload);
                        break;
                    case "/devices/state/changed":
                        // Device (dis)connected or switched between wireless and cable
                        LoadDevices(_ws);
                        break;
                    case "/battery/state/changed":
                    case { } when BatteryDeviceStateRegex().IsMatch(ghubmsg.Path):
                        ParseBatteryUpdate(ghubmsg.Payload);
                        break;
                }
            }
            catch (Exception e)
            {
                // An exception in here would end the subscription and with that all further updates
                Debug.WriteLine($"Failed to parse message of LGHUB_agent: {e}");
            }
        }

        protected void LoadDevices(JObject? payload)
        {
            if (payload?["deviceInfos"] is not JArray deviceInfos)
            {
                Debug.WriteLine("Failed to parse device list, LGHUB_agent is probably starting up");
                return;
            }

            foreach (var deviceToken in deviceInfos)
            {
                if ((string?)deviceToken["id"] is not { Length: > 0 } deviceId) { continue; }

                if (!Enum.TryParse((string?)deviceToken["deviceType"], true, out DeviceType deviceType))
                {
                    deviceType = DeviceType.Mouse;
                }

                _deviceEventBus.Publish(new InitMessage(
                    deviceId,
                    (string?)deviceToken["extendedDisplayName"] ?? (string?)deviceToken["displayName"] ?? deviceId,
                    (bool?)deviceToken.SelectToken("capabilities.hasBatteryStatus") ?? false,
                    deviceType
                ));

                _ws?.Send(JsonConvert.SerializeObject(new
                {
                    msgId = "",
                    verb = "GET",
                    path = $"/battery/{deviceId}/state"
                }));
            }
        }

        protected void ParseBatteryUpdate(JObject? payload)
        {
            // Not all fields are always present, e.g. there might be no estimated mileage while charging
            if ((string?)payload?["deviceId"] is not { Length: > 0 } deviceId) { return; }

            _deviceEventBus.Publish(new UpdateMessage(
                deviceId,
                (double?)payload["percentage"] ?? -1,
                (bool?)payload["charging"] switch
                {
                    true => PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING,
                    false => PowerSupplyStatus.POWER_SUPPLY_STATUS_NOT_CHARGING,
                    null => PowerSupplyStatus.POWER_SUPPLY_STATUS_UNKNOWN,
                },
                0,
                DateTime.Now,
                (double?)payload["mileage"] ?? -1
            ));
        }

        public void RediscoverDevices()
        {
            // Both only trigger the work and are completed on return
            _ = StopAsync(CancellationToken.None);
            _ = StartAsync(CancellationToken.None);
        }
    }
}
