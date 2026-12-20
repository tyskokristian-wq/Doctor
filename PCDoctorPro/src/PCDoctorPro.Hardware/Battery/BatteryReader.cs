using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Wmi;

namespace PCDoctorPro.Hardware.Providers;

[SupportedOSPlatform("windows")]
public static class BatteryReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    public static BatteryInfo? Read(ILogger? log)
    {
        try
        {
            GetSystemPowerStatus(out var ps);
            var rows = WmiHelper.Query("SELECT Name, Manufacturer, DesignCapacity, FullChargeCapacity, DesignVoltage FROM Win32_Battery", log: log);
            var row = rows.FirstOrDefault();
            if (row is null)
            {
                // No battery (desktop) — but distinguish "no battery" from error:
                if (ps.BatteryFlag == 128) return new BatteryInfo { Present = false, PowerSource = PowerSourceKind.Ac };
                return new BatteryInfo { Present = false };
            }
            var design = ToMwh(WmiHelper.GetUint(row, "DesignCapacity"));
            var full = ToMwh(WmiHelper.GetUint(row, "FullChargeCapacity"));
            var (health, wear) = BatteryInfo.CalculateWear(design, full);
            var pct = ps.BatteryLifePercent <= 100 ? (int)ps.BatteryLifePercent : (int?)null;
            return new BatteryInfo
            {
                Present = true,
                Name = WmiHelper.GetString(row, "Name") ?? "Battery",
                Manufacturer = WmiHelper.GetString(row, "Manufacturer"),
                DesignCapacityMwh = design,
                FullChargeCapacityMwh = full,
                ChargePercent = pct,
                VoltageMv = (int?)WmiHelper.GetUint(row, "DesignVoltage"),
                PowerSource = ps.ACLineStatus == 1 ? PowerSourceKind.Ac : ps.ACLineStatus == 0 ? PowerSourceKind.Battery : PowerSourceKind.Unknown,
                RemainingTime = ps.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(ps.BatteryLifeTime) : null,
                HealthPercent = health,
                WearPercent = wear,
            };
        }
        catch (Exception ex)
        {
            log?.LogWarning(ex, "Battery query failed");
            return null;
        }
    }

    private static int? ToMwh(uint? v) => v is null or 0 ? null : (int)Math.Min(v.Value, int.MaxValue);
}
