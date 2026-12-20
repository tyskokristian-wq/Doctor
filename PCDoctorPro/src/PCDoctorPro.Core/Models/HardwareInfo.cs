using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Models;

public sealed record CpuInfo
{
    public string Vendor { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Architecture { get; init; } = string.Empty;
    public string? Codename { get; init; }
    public string? Socket { get; init; }
    public int PhysicalCores { get; init; }
    public int LogicalProcessors { get; init; }
    public int? PerformanceCores { get; init; }
    public int? EfficiencyCores { get; init; }
    public double? BaseClockMhz { get; init; }
    public double? MaxClockMhz { get; init; }
    public long? L1CacheBytes { get; init; }
    public long? L2CacheBytes { get; init; }
    public long? L3CacheBytes { get; init; }
    public IReadOnlyList<string> Instructions { get; init; } = Array.Empty<string>();
    public bool? VirtualizationEnabled { get; init; }
    public double? TjMaxCelsius { get; init; }
    public ThermalLimitSource TjMaxSource { get; init; } = ThermalLimitSource.Unknown;
    public bool IsMobile { get; init; }
}

public sealed record GpuInfo
{
    public int Index { get; init; }
    public GpuVendor Vendor { get; init; } = GpuVendor.Unknown;
    public string VendorName { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsIntegrated { get; init; }
    public bool IsSoftwareAdapter { get; init; }
    public ulong? DedicatedMemoryBytes { get; init; }
    public ulong? SharedMemoryBytes { get; init; }
    public string? DriverVersion { get; init; }
    public DateTime? DriverDate { get; init; }
    public string? DirectXVersion { get; init; }
    public string? PnpDeviceId { get; init; }
    public double? ThermalLimitCelsius { get; init; }
    public ThermalLimitSource ThermalLimitSource { get; init; } = ThermalLimitSource.Unknown;
    public bool IsMobile { get; init; }
}

public sealed record MemoryModuleInfo
{
    public string Slot { get; init; } = string.Empty;
    public string? Manufacturer { get; init; }
    public string? PartNumber { get; init; }
    public string? SerialNumber { get; init; }
    public ulong CapacityBytes { get; init; }
    public uint? SpeedMtps { get; init; }
    public uint? ConfiguredSpeedMtps { get; init; }
    public MemoryTechnology Technology { get; init; } = MemoryTechnology.Unknown;
    public string? FormFactor { get; init; }
}

public sealed record MemoryInfo
{
    public ulong TotalBytes { get; init; }
    public ulong AvailableBytes { get; init; }
    public double UsedPercent { get; init; }
    public MemoryTechnology Technology { get; init; } = MemoryTechnology.Unknown;
    public uint? SpeedMtps { get; init; }
    public int SlotCount { get; init; }
    public int PopulatedSlots { get; init; }
    public IReadOnlyList<MemoryModuleInfo> Modules { get; init; } = Array.Empty<MemoryModuleInfo>();
    public string? ChannelMode { get; init; }
}

public sealed record SmartAttribute
{
    public byte Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public int? Current { get; init; }
    public int? Worst { get; init; }
    public long RawValue { get; init; }
    public bool IsCritical { get; init; }
    public bool VendorSpecificInterpretation { get; init; } = true;
}

public sealed record StorageInfo
{
    public int Index { get; init; }
    public string Model { get; init; } = string.Empty;
    public string? Manufacturer { get; init; }
    public string? SerialNumber { get; init; }
    public string? Firmware { get; init; }
    public StorageMediaType MediaType { get; init; } = StorageMediaType.Unknown;
    public string InterfaceType { get; init; } = string.Empty;
    public ulong SizeBytes { get; init; }
    public ulong FreeBytes { get; init; }
    public bool? SmartOk { get; init; }
    public double? TemperatureCelsius { get; init; }
    public TimeSpan? PowerOnTime { get; init; }
    public long? PowerOnCount { get; init; }
    public ulong? BytesRead { get; init; }
    public ulong? BytesWritten { get; init; }
    public long? ReallocatedSectors { get; init; }
    public long? PendingSectors { get; init; }
    public long? UncorrectableErrors { get; init; }
    public double? PercentageUsed { get; init; }
    public double? SpareAvailablePercent { get; init; }
    public IReadOnlyList<string> CriticalWarnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SmartAttribute> Attributes { get; init; } = Array.Empty<SmartAttribute>();
    public IReadOnlyList<string> LogicalDrives { get; init; } = Array.Empty<string>();
}

public sealed record MotherboardInfo
{
    public string Manufacturer { get; init; } = string.Empty;
    public string Product { get; init; } = string.Empty;
    public string? Version { get; init; }
    public string? SerialNumber { get; init; }
    public string? Chipset { get; init; }
    public string BiosVendor { get; init; } = string.Empty;
    public string BiosVersion { get; init; } = string.Empty;
    public DateTime? BiosDate { get; init; }
    public bool? IsUefi { get; init; }
    public bool? SecureBootEnabled { get; init; }
    public string? TpmStatus { get; init; }
}

public sealed record BatteryInfo
{
    public bool Present { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Manufacturer { get; init; }
    public int? DesignCapacityMwh { get; init; }
    public int? FullChargeCapacityMwh { get; init; }
    public int? CurrentCapacityMwh { get; init; }
    public int? VoltageMv { get; init; }
    public int? CycleCount { get; init; }
    public int? ChargeRateMw { get; init; }
    public int? DischargeRateMw { get; init; }
    public int? ChargePercent { get; init; }
    public double? TemperatureCelsius { get; init; }
    public PowerSourceKind PowerSource { get; init; } = PowerSourceKind.Unknown;
    public TimeSpan? RemainingTime { get; init; }
    public double? HealthPercent { get; init; }
    public double? WearPercent { get; init; }

    public static (double? health, double? wear) CalculateWear(int? designMwh, int? fullMwh)
    {
        if (!designMwh.HasValue || !fullMwh.HasValue || designMwh.Value <= 0 || fullMwh.Value <= 0)
            return (null, null);
        var health = (double)fullMwh.Value / designMwh.Value * 100.0;
        if (double.IsNaN(health) || double.IsInfinity(health))
            return (null, null);
        health = Math.Clamp(health, 0, 130);
        return (health, Math.Max(0, 100 - health));
    }
}

public sealed record PowerInfo
{
    public double? CpuPackageWatts { get; init; }
    public double? GpuWatts { get; init; }
    public double? SystemEstimatedWatts { get; init; }
    public bool SystemEstimatedIsApproximate { get; init; } = true;
    public double? Volts12 { get; init; }
    public double? Volts5 { get; init; }
    public double? Volts33 { get; init; }
    public double? PsuTemperatureCelsius { get; init; }
    public double? PsuFanRpm { get; init; }
    public string? PsuModelDeclared { get; init; }
    public int? PsuRatedWattsDeclared { get; init; }
}

public sealed record SystemInfo
{
    public string MachineName { get; init; } = string.Empty;
    public string OsName { get; init; } = string.Empty;
    public string OsVersion { get; init; } = string.Empty;
    public string OsBuild { get; init; } = string.Empty;
    public bool Is64Bit { get; init; } = true;
    public string? SystemManufacturer { get; init; }
    public string? SystemModel { get; init; }
    public ChassisKind Chassis { get; init; } = ChassisKind.Unknown;
    public bool IsLaptop { get; init; }
    public bool IsAdministrator { get; init; }
    public string AppVersion { get; init; } = string.Empty;
    public DateTimeOffset CollectedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record MachineSnapshot
{
    public SystemInfo System { get; init; } = new();
    public CpuInfo Cpu { get; init; } = new();
    public IReadOnlyList<GpuInfo> Gpus { get; init; } = Array.Empty<GpuInfo>();
    public MemoryInfo Memory { get; init; } = new();
    public IReadOnlyList<StorageInfo> Storage { get; init; } = Array.Empty<StorageInfo>();
    public MotherboardInfo Motherboard { get; init; } = new();
    public BatteryInfo? Battery { get; init; }
    public PowerInfo Power { get; init; } = new();
    public IReadOnlyList<SensorSnapshot> Sensors { get; init; } = Array.Empty<SensorSnapshot>();
    public string HardwareFingerprint { get; init; } = string.Empty;
}
