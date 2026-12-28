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
            byte level = ret.GetParam(1);

            var status = ret.GetParam(2) switch
            {
                0 => POWER_SUPPLY_STATUS_DISCHARGING,
                1 or 2 => POWER_SUPPLY_STATUS_CHARGING,
                3 => POWER_SUPPLY_STATUS_FULL,
                // 4 is a charging error, unlike with 0x1000 where it stands for slow charging
                _ => POWER_SUPPLY_STATUS_NOT_CHARGING,
            };

            if (batPercent == 0)
            {
                // Not all devices report a percentage, approximate it from the level
                batPercent = level switch
                {
                    { } when status == POWER_SUPPLY_STATUS_FULL => 100,
                    { } when (level & 0x08) != 0 => 90, // Full
                    { } when (level & 0x04) != 0 => 50, // Good
                    { } when (level & 0x02) != 0 => 20, // Low
                    { } when (level & 0x01) != 0 => 5, // Critical
                    _ => BatteryUpdateReturn.UNKNOWN_PERCENTAGE,
                };
            }

            return new BatteryUpdateReturn(batPercent, status, mv);
        }

    }
}
