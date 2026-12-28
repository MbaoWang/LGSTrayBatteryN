using CommunityToolkit.Mvvm.ComponentModel;
using LGSTrayPrimitives;
using System.Security;

namespace LGSTrayCore
{
    public partial class LogiDevice : ObservableObject
    {
        public const string NOT_FOUND = "NOT FOUND";

        [ObservableProperty]
        private DeviceType _deviceType;

        [ObservableProperty]
        private string _deviceId = NOT_FOUND;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private string _deviceName = NOT_FOUND;

        [ObservableProperty]
        private bool _hasBattery = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double _batteryPercentage = -1;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double _batteryVoltage;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private double _batteryMileage;


        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private PowerSupplyStatus _powerSupplyStatus;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ToolTipString))]
        private DateTimeOffset _lastUpdate = DateTimeOffset.MinValue;

        public string ToolTipString
        {
            get
            {
                string percentage = (BatteryPercentage < 0) ? "?" : $"{BatteryPercentage:f2}";
                string charging = (PowerSupplyStatus == PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING) ? " (Charging)" : "";
#if DEBUG
                return $"{DeviceName}, {percentage}%{charging} - {LastUpdate}";
#else
                return $"{DeviceName}, {percentage}%{charging}";
#endif
            }
        }

        public Func<Task>? UpdateBatteryFunc;
        public async Task UpdateBatteryAsync()
        {
            if (UpdateBatteryFunc != null)
            {
                await UpdateBatteryFunc.Invoke();
            }
        }

        partial void OnLastUpdateChanged(DateTimeOffset value)
        {
            Console.WriteLine(ToolTipString);
        }

        public string GetXmlData()
        {
            return
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<xml>" +
                $"<device_id>{SecurityElement.Escape(DeviceId)}</device_id>" +
                $"<device_name>{SecurityElement.Escape(DeviceName)}</device_name>" +
                $"<device_type>{DeviceType}</device_type>" +
                $"<battery_percent>{BatteryPercentage:f2}</battery_percent>" +
                $"<battery_voltage>{BatteryVoltage:f2}</battery_voltage>" +
                $"<mileage>{BatteryMileage:f2}</mileage>" +
                $"<charging>{PowerSupplyStatus == PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING}</charging>" +
                $"<last_update>{LastUpdate}</last_update>" +
                $"</xml>"
                ;
        }
    }
}
