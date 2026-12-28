using CommunityToolkit.Mvvm.ComponentModel;
using Hardcodet.Wpf.TaskbarNotification;
using LGSTrayCore;
using LGSTrayPrimitives;
using LGSTrayPrimitives.MessageStructs;
using Microsoft.Extensions.Options;
using System;

namespace LGSTrayUI
{
    public class LogiDeviceViewModelFactory
    {
        private readonly LogiDeviceIconFactory _logiDeviceIconFactory;
        private readonly AppSettings _appSettings;

        public LogiDeviceViewModelFactory(LogiDeviceIconFactory logiDeviceIconFactory, IOptions<AppSettings> appSettings)
        {
            _logiDeviceIconFactory = logiDeviceIconFactory;
            _appSettings = appSettings.Value;
        }

        public LogiDeviceViewModel CreateViewModel(Action<LogiDeviceViewModel>? config = null)
        {
            LogiDeviceViewModel output = new(_logiDeviceIconFactory, new(_appSettings.UI.LowBatteryThreshold));
            config?.Invoke(output);

            return output;
        }
    }

    public partial class LogiDeviceViewModel : LogiDevice
    {
        private readonly LogiDeviceIconFactory _logiDeviceIconFactory;
        private readonly LowBatteryReminder _lowBatteryReminder;

        [ObservableProperty]
        private bool _isChecked = false;

        private LogiDeviceIcon? taskbarIcon;

        // Name is not known before that, for devices that were selected previously
        private bool _isInitialised = false;

        public LogiDeviceViewModel(LogiDeviceIconFactory logiDeviceIconFactory, LowBatteryReminder lowBatteryReminder)
        {
            _logiDeviceIconFactory = logiDeviceIconFactory;
            _lowBatteryReminder = lowBatteryReminder;
        }

        partial void OnIsCheckedChanged(bool oldValue, bool newValue)
        {
            if (newValue)
            {
                taskbarIcon ??= _logiDeviceIconFactory.CreateDeviceIcon(this);
            }
            else
            {
                taskbarIcon?.Dispose();
                taskbarIcon = null;
            }
        }

        public void UpdateState(InitMessage initMessage)
        {
            if (string.IsNullOrEmpty(DeviceId) || DeviceId == NOT_FOUND)
            {
                DeviceId = initMessage.deviceId;
            }

            DeviceName = initMessage.deviceName;
            HasBattery = initMessage.hasBattery;
            DeviceType = initMessage.deviceType;
            _isInitialised = true;
        }

        public void UpdateState(UpdateMessage updateMessage)
        {
            // Some devices do not know their level while charging, keep the last known one
            if (updateMessage.batteryPercentage >= 0)
            {
                BatteryPercentage = updateMessage.batteryPercentage;
            }

            PowerSupplyStatus = updateMessage.powerSupplyStatus;
            BatteryVoltage = Math.Max(updateMessage.batteryMVolt, 0) / 1000.0;
            BatteryMileage = updateMessage.Mileage;
            LastUpdate = updateMessage.updateTime;

            // Only selected devices have an icon. Others do not count as reminded, they could be selected later on.
            if (taskbarIcon != null
                && _isInitialised
                && _lowBatteryReminder.ShouldRemind(updateMessage.batteryPercentage, updateMessage.powerSupplyStatus))
            {
                taskbarIcon.ShowLowBattery();
            }
        }
    }
}
