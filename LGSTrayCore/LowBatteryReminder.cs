using LGSTrayPrimitives;

namespace LGSTrayCore
{
    /// <summary>
    /// Decides whether the user should be reminded to charge a device. This is only done once after the app was started,
    /// with the first battery level that is known.
    /// </summary>
    /// <param name="threshold">Percentage up to which to remind, 0 to never do so</param>
    public class LowBatteryReminder(int threshold)
    {
        private bool _isDone = false;

        public bool ShouldRemind(double batteryPercentage, PowerSupplyStatus powerSupplyStatus)
        {
            if (_isDone || batteryPercentage < 0) { return false; }
            _isDone = true;

            return batteryPercentage <= threshold
                && threshold > 0
                && powerSupplyStatus is not (PowerSupplyStatus.POWER_SUPPLY_STATUS_CHARGING or PowerSupplyStatus.POWER_SUPPLY_STATUS_FULL);
        }
    }
}
