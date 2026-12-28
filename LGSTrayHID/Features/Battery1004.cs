using LGSTrayPrimitives;
using static LGSTrayPrimitives.PowerSupplyStatus;

namespace LGSTrayHID.Features
{
    public static class Battery1004
    {
        public static async Task<BatteryUpdateReturn?> GetBatteryAsync(HidppDevice device)
        {
            if (await device.RequestBatteryAsync(0x01) is not Hidpp20 ret) { return null; }

            int mv = -1;
            double batPercent = ret.GetParam(0);
            if (batPercent == 0)
            {
                // Not all devices report a percentage, approximate it from the level
                batPercent = ret.GetParam(1) switch
                {
                    8 => 90, // Full
                    4 => 50, // Good
                    2 => 20, // Low
                    1 => 5, // Critical
                    _ => 0,
                };
            }

            var status = ret.GetParam(2) switch
            {
                0 => POWER_SUPPLY_STATUS_DISCHARGING,
                1 or 2 => POWER_SUPPLY_STATUS_CHARGING,
                3 => POWER_SUPPLY_STATUS_FULL,
                _ => POWER_SUPPLY_STATUS_NOT_CHARGING,
            };
            return new BatteryUpdateReturn(batPercent, status, mv);
        }

    }
}
