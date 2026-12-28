using LGSTrayCore;
using LGSTrayPrimitives.MessageStructs;
using MessagePipe;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Windows;

namespace LGSTrayUI
{
    public class LogiDeviceCollection : ILogiDeviceCollection
    {
        private readonly UserSettingsWrapper _userSettings;
        private readonly LogiDeviceViewModelFactory _logiDeviceViewModelFactory;
        private readonly ISubscriber<IPCMessage> _subscriber;

        public ObservableCollection<LogiDeviceViewModel> Devices { get; } = [];

        // The collection itself may only be used from the UI thread. This is for the webserver, which should not have to
        // wait for the UI, especially not while the app is shutting down.
        private volatile LogiDevice[] _devicesSnapshot = [];
        public IEnumerable<LogiDevice> GetDevices() => _devicesSnapshot;

        public LogiDeviceCollection(
            UserSettingsWrapper userSettings,
            LogiDeviceViewModelFactory logiDeviceViewModelFactory,
            ISubscriber<IPCMessage> subscriber
        )
        {
            _userSettings = userSettings;
            _logiDeviceViewModelFactory = logiDeviceViewModelFactory;
            _subscriber = subscriber;

            Devices.CollectionChanged += (_, _) => _devicesSnapshot = [.. Devices];

            _subscriber.Subscribe(x =>
            {
                if (x is InitMessage initMessage)
                {
                    OnInitMessage(initMessage);
                }
                else if (x is UpdateMessage updateMessage)
                {
                    OnUpdateMessage(updateMessage);
                }
            });

            LoadPreviouslySelectedDevices();
        }

        private void LoadPreviouslySelectedDevices()
        {
            foreach (var deviceId in _userSettings.SelectedDevices)
            {
                if (string.IsNullOrEmpty(deviceId))
                {
                    continue;
                }

                Devices.Add(
                    _logiDeviceViewModelFactory.CreateViewModel((x) =>
                    {
                        x.DeviceId = deviceId!;
                        x.DeviceName = "Not Initialised";
                        x.IsChecked = true;
                    })
                );
            }
        }

        public bool TryGetDevice(string deviceId, [NotNullWhen(true)] out LogiDevice? device)
        {
            device = Devices.FirstOrDefault(x => x.DeviceId == deviceId);

            return device != null;
        }

        public void OnInitMessage(InitMessage initMessage)
        {
            // The same device can show up twice in a short time (via receiver and via cable), so the check for an
            // existing device has to be on the UI thread as well.
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                var device = Devices.FirstOrDefault(x => x.DeviceId == initMessage.deviceId);
                if (device != null)
                {
                    device.UpdateState(initMessage);
                    return;
                }

                Devices.Add(_logiDeviceViewModelFactory.CreateViewModel((x) => x.UpdateState(initMessage)));
            });
        }

        public void OnUpdateMessage(UpdateMessage updateMessage)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                var device = Devices.FirstOrDefault(dev => dev.DeviceId == updateMessage.deviceId);
                if (device == null) { return; }

                device.UpdateState(updateMessage);
            });
        }
    }
}
