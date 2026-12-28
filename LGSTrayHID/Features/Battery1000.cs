using LGSTrayPrimitives;
using static LGSTrayPrimitives.PowerSupplyStatus;

namespace LGSTrayHID.Features
{
    public static class Battery1000
    {
        public static async Task<BatteryUpdateReturn?> GetBatteryAsync(HidppDevice device)
        {
            if (await device.RequestBatteryAsync(0x00) is not Hidpp20 ret) { return null; }

            int mv = -1;
            double batPercent = ret.GetParam(0);
            var status = ret.GetParam(2) switch
            {
                0 => POWER_SUPPLY_STATUS_DISCHARGING,
                1 or 2 => POWER_SUPPLY_STATUS_CHARGING,
                3 => POWER_SUPPLY_STATUS_FULL,
                4 => POWER_SUPPLY_STATUS_CHARGING,
                _ => POWER_SUPPLY_STATUS_NOT_CHARGING,
            };

            // Level is only reported while discharging, otherwise 0 stands for unknown
            if (status == POWER_SUPPLY_STATUS_FULL)
            {
                batPercent = 100;
            }
            else if (status != POWER_SUPPLY_STATUS_DISCHARGING && batPercent == 0)
            {
                batPercent = BatteryUpdateReturn.UNKNOWN_PERCENTAGE;
            }

            return new BatteryUpdateReturn(batPercent, status, mv);
        }
    }
}
