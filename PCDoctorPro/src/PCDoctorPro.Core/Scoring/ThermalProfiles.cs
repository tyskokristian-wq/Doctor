using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Scoring;

/// <summary>Conservative documented/fallback thermal limits. Explicitly approximate when fallback.</summary>
public sealed record ThermalProfile
{
    public ThermalProfileKind Kind { get; init; }
    public double WarnTempC { get; init; }
    public double CriticalTempC { get; init; }
    public double AssumedLimitC { get; init; }
    public ThermalLimitSource LimitSource { get; init; }
    public string Notes { get; init; } = string.Empty;
}

public static class ThermalProfiles
{
    public static ThermalProfile For(ThermalProfileKind kind) => kind switch
    {
        ThermalProfileKind.DesktopCpu => new() { Kind = kind, WarnTempC = 80, CriticalTempC = 95, AssumedLimitC = 100, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic desktop CPU fallback; prefer CPU TjMax." },
        ThermalProfileKind.MobileCpu => new() { Kind = kind, WarnTempC = 85, CriticalTempC = 100, AssumedLimitC = 105, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic mobile CPU fallback; prefer CPU TjMax." },
        ThermalProfileKind.DesktopGpu => new() { Kind = kind, WarnTempC = 80, CriticalTempC = 90, AssumedLimitC = 93, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic discrete GPU fallback." },
        ThermalProfileKind.MobileGpu => new() { Kind = kind, WarnTempC = 80, CriticalTempC = 90, AssumedLimitC = 92, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic mobile GPU fallback." },
        ThermalProfileKind.IntegratedGpu => new() { Kind = kind, WarnTempC = 80, CriticalTempC = 95, AssumedLimitC = 100, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "iGPU shares CPU package limits; prefer CPU TjMax." },
        ThermalProfileKind.NvmeSsd => new() { Kind = kind, WarnTempC = 65, CriticalTempC = 78, AssumedLimitC = 83, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic NVMe fallback; throttling often starts ~75-80C." },
        ThermalProfileKind.SataSsd => new() { Kind = kind, WarnTempC = 60, CriticalTempC = 70, AssumedLimitC = 75, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic SATA SSD fallback." },
        ThermalProfileKind.Hdd => new() { Kind = kind, WarnTempC = 50, CriticalTempC = 58, AssumedLimitC = 60, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic HDD fallback." },
        ThermalProfileKind.Vrm => new() { Kind = kind, WarnTempC = 90, CriticalTempC = 110, AssumedLimitC = 115, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic VRM fallback." },
        _ => new() { Kind = ThermalProfileKind.Motherboard, WarnTempC = 60, CriticalTempC = 75, AssumedLimitC = 80, LimitSource = ThermalLimitSource.ConservativeFallback, Notes = "Generic motherboard fallback." },
    };

    public static ThermalProfileKind CpuKind(bool isMobile)
        => isMobile ? ThermalProfileKind.MobileCpu : ThermalProfileKind.DesktopCpu;

    public static ThermalProfileKind GpuKind(bool integrated, bool mobile)
        => integrated ? ThermalProfileKind.IntegratedGpu
        : mobile ? ThermalProfileKind.MobileGpu : ThermalProfileKind.DesktopGpu;
}
