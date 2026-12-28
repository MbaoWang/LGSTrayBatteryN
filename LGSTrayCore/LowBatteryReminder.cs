using LGSTrayPrimitives;

namespace LGSTrayCore
{
    /// <summary>
    /// Decides when the user should be reminded to charge a device. Once each time the battery gets low, which includes
    /// it already being low when the app is started.
    /// </summary>
    /// <param name="threshold">Remind below this percentage, 0 to never do so</param>
    public class LowBatteryReminder(int threshold)
    {
        // The reported level can go back and forth a bit, that should not cause another reminder
        private const int RESET_MARGIN = 5;

        private bool _isReminded = false;

        public bool ShouldRemind(double batteryPercentage, PowerSupplyStatus powerSupplyStatus)
        {
            bool isLow = batteryPercentage >= 0 && batteryPercentage < threshold;
            if (!isLow && batteryPercentage >= Math.Min(threshold + RESET_MARGIN, 100))
            {
                _isReminded = false;
            }

            bool isCharging = powerSupplyStatus is PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING or PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL;
            if (!isLow || isCharging || _isReminded) { return false; }

            _isReminded = true;
            return true;
        }
    }
}
