using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Hardware.Providers;

/// <summary>
/// Deterministic mock provider for automated tests and UI development.
/// NEVER used automatically in production: only when explicitly enabled
/// (demo mode), and the UI must show a "Demo data" banner.
/// </summary>
public sealed class MockHardwareProvider : IHardwareProvider
{
    public enum Scenario
    {
        HealthyDesktop,
        CpuOverheat,
        GpuOverheat,
        NoSensors,
        MemoryErrors,
        WornSsd,
        CriticalSmart,
        NoAdmin,
        NoDiscreteGpu,
        MultiGpu,
        LaptopWornBattery,
        SensorLoss,
    }

    private readonly ILogger? _log;
    public Scenario ActiveScenario { get; set; } = Scenario.HealthyDesktop;
    public string ProviderName => "Mock";
    public int Priority => 1000;
    public bool IsAvailable => true;

    public MockHardwareProvider(ILogger<MockHardwareProvider>? log = null) => _log = log;

    public Task<SystemInfo> GetSystemInfoAsync(CancellationToken ct = default) => Task.FromResult(new SystemInfo
    {
        MachineName = "DEMO-PC",
        OsName = "Microsoft Windows 11 Pro (demo)",
        OsVersion = "10.0.22631",
        OsBuild = "22631",
        Is64Bit = true,
        SystemManufacturer = "Demo",
        SystemModel = ActiveScenario == Scenario.LaptopWornBattery ? "Demo Laptop 15" : "Demo Desktop",
        Chassis = ActiveScenario == Scenario.LaptopWornBattery ? ChassisKind.Laptop : ChassisKind.Desktop,
        IsLaptop = ActiveScenario == Scenario.LaptopWornBattery,
        IsAdministrator = ActiveScenario != Scenario.NoAdmin,
        AppVersion = "1.0.0-demo",
    });

    public Task<CpuInfo> GetCpuInfoAsync(CancellationToken ct = default) => Task.FromResult(new CpuInfo
    {
        Vendor = "GenuineIntel",
        Name = "Intel Core i7-13700K (demo)",
        Architecture = "x64",
        Socket = "LGA1700",
        PhysicalCores = 16,
        LogicalProcessors = 24,
        PerformanceCores = 8,
        EfficiencyCores = 8,
        BaseClockMhz = 3400,
        MaxClockMhz = 5400,
        L2CacheBytes = 30 * 1024 * 1024,
        L3CacheBytes = 30 * 1024 * 1024,
        Instructions = new[] { "x86-64", "SSE4.2", "AVX", "AVX2" },
        VirtualizationEnabled = true,
        TjMaxCelsius = 100,
        TjMaxSource = Core.Enums.ThermalLimitSource.LocalDatabase,
    });

    public Task<IReadOnlyList<GpuInfo>> GetGpuInfoAsync(CancellationToken ct = default)
    {
        IReadOnlyList<GpuInfo> list = ActiveScenario switch
        {
            Scenario.NoDiscreteGpu => new[]
            {
                new GpuInfo { Index = 0, Vendor = GpuVendor.Intel, VendorName = "Intel", Name = "Intel UHD Graphics 770 (demo)", IsIntegrated = true, DedicatedMemoryBytes = 128 * 1024 * 1024, DriverVersion = "31.0.101.0" },
            },
            Scenario.MultiGpu => new[]
            {
                new GpuInfo { Index = 0, Vendor = GpuVendor.Nvidia, VendorName = "NVIDIA", Name = "NVIDIA GeForce RTX 4070 (demo)", DedicatedMemoryBytes = 12UL * 1024 * 1024 * 1024, DriverVersion = "551.0" },
                new GpuInfo { Index = 1, Vendor = GpuVendor.Intel, VendorName = "Intel", Name = "Intel UHD Graphics 770 (demo)", IsIntegrated = true, DedicatedMemoryBytes = 128 * 1024 * 1024, DriverVersion = "31.0.101.0" },
            },
            _ => new[]
            {
                new GpuInfo { Index = 0, Vendor = GpuVendor.Nvidia, VendorName = "NVIDIA", Name = "NVIDIA GeForce RTX 4070 (demo)", DedicatedMemoryBytes = 12UL * 1024 * 1024 * 1024, DriverVersion = "551.0", ThermalLimitCelsius = 83, ThermalLimitSource = Core.Enums.ThermalLimitSource.LocalDatabase },
            },
        };
        return Task.FromResult(list);
    }

    public Task<MemoryInfo> GetMemoryInfoAsync(CancellationToken ct = default) => Task.FromResult(new MemoryInfo
    {
        TotalBytes = 32UL * 1024 * 1024 * 1024,
        AvailableBytes = 20UL * 1024 * 1024 * 1024,
        UsedPercent = 37.5,
        Technology = MemoryTechnology.Ddr5,
        SpeedMtps = 5600,
        SlotCount = 4,
        PopulatedSlots = 2,
        ChannelMode = "Dual channel",
        Modules = new[]
        {
            new MemoryModuleInfo { Slot = "DIMM_A1", Manufacturer = "Demo", PartNumber = "DEMO5600-16G", CapacityBytes = 16UL*1024*1024*1024, SpeedMtps = 5600, ConfiguredSpeedMtps = 5600, Technology = MemoryTechnology.Ddr5 },
            new MemoryModuleInfo { Slot = "DIMM_B1", Manufacturer = "Demo", PartNumber = "DEMO5600-16G", CapacityBytes = 16UL*1024*1024*1024, SpeedMtps = 5600, ConfiguredSpeedMtps = 5600, Technology = MemoryTechnology.Ddr5 },
        }
    });

    public Task<IReadOnlyList<StorageInfo>> GetStorageInfoAsync(CancellationToken ct = default)
    {
        var worn = ActiveScenario is Scenario.WornSsd or Scenario.CriticalSmart;
        var critical = ActiveScenario == Scenario.CriticalSmart;
        IReadOnlyList<StorageInfo> list = new[]
        {
            new StorageInfo
            {
                Index = 0, Model = "DEMO NVMe 1TB", Manufacturer = "Demo", SerialNumber = "DEMO123456",
                Firmware = "1.0", MediaType = StorageMediaType.NvmeSsd, InterfaceType = "NVMe",
                SizeBytes = 1024UL*1024*1024*1024, FreeBytes = 400UL*1024*1024*1024,
                SmartOk = !critical, TemperatureCelsius = 45,
                PowerOnCount = 500,
                PercentageUsed = worn ? 92 : 12,
                CriticalWarnings = critical ? new[] { "Available spare below threshold" } : Array.Empty<string>(),
                ReallocatedSectors = critical ? 120 : 0,
                PendingSectors = critical ? 8 : 0,
                UncorrectableErrors = critical ? 3 : 0,
                LogicalDrives = new[] { "C:" },
            }
        };
        return Task.FromResult(list);
    }

    public Task<MotherboardInfo> GetMotherboardInfoAsync(CancellationToken ct = default) => Task.FromResult(new MotherboardInfo
    {
        Manufacturer = "Demo", Product = "DEMO Z790", Version = "1.0",
        BiosVendor = "Demo", BiosVersion = "1.0.0", BiosDate = new DateTime(2024, 1, 15),
        IsUefi = true, SecureBootEnabled = true, TpmStatus = "Present (2.0), enabled: True, activated: True",
    });

    public Task<BatteryInfo?> GetBatteryInfoAsync(CancellationToken ct = default)
    {
        if (ActiveScenario != Scenario.LaptopWornBattery)
            return Task.FromResult<BatteryInfo?>(new BatteryInfo { Present = false });
        var (health, wear) = BatteryInfo.CalculateWear(86000, 52000);
        return Task.FromResult<BatteryInfo?>(new BatteryInfo
        {
            Present = true, Name = "Demo Battery", Manufacturer = "Demo",
            DesignCapacityMwh = 86000, FullChargeCapacityMwh = 52000,
            ChargePercent = 78, PowerSource = PowerSourceKind.Ac,
            HealthPercent = health, WearPercent = wear,
        });
    }

    /// <summary>Builds deterministic mock sensors for the active scenario.</summary>
    public IReadOnlyList<SensorReading> BuildMockSensors()
    {
        var list = new List<SensorReading>();
        if (ActiveScenario == Scenario.NoSensors) return list;
        void Add(ComponentType c, string comp, SensorKind kind, string name, double value, string unit)
        {
            var r = new SensorReading(new SensorDescriptor
            {
                Id = $"mock:{c}:{name}", Name = name, Component = c, ComponentName = comp,
                Kind = kind, Unit = unit, Source = SensorSources.Mock,
            });
            r.Update(value, DataAvailability.Available);
            list.Add(r);
        }
        var cpuTemp = ActiveScenario == Scenario.CpuOverheat ? 97 : 55;
        var gpuTemp = ActiveScenario == Scenario.GpuOverheat ? 89 : 60;
        Add(ComponentType.Cpu, "Intel Core i7-13700K", SensorKind.Temperature, "CPU Package", cpuTemp, "°C");
        Add(ComponentType.Cpu, "Intel Core i7-13700K", SensorKind.Load, "CPU Total", 25, "%");
        Add(ComponentType.Cpu, "Intel Core i7-13700K", SensorKind.Clock, "CPU Core #1", 4900, "MHz");
        Add(ComponentType.Cpu, "Intel Core i7-13700K", SensorKind.Power, "CPU Package", 90, "W");
        if (ActiveScenario != Scenario.NoDiscreteGpu)
        {
            Add(ComponentType.Gpu, "RTX 4070", SensorKind.Temperature, "GPU Core", gpuTemp, "°C");
            Add(ComponentType.Gpu, "RTX 4070", SensorKind.Load, "GPU Core", 40, "%");
            Add(ComponentType.Gpu, "RTX 4070", SensorKind.FanSpeed, "GPU Fan", 1500, "RPM");
            Add(ComponentType.Gpu, "RTX 4070", SensorKind.Power, "GPU Power", 150, "W");
        }
        Add(ComponentType.Storage, "DEMO NVMe 1TB", SensorKind.Temperature, "Drive Temperature", 45, "°C");
        Add(ComponentType.Motherboard, "DEMO Z790", SensorKind.FanSpeed, "Chassis Fan", 900, "RPM");
        if (ActiveScenario == Scenario.SensorLoss)
        {
            // One sensor that immediately goes stale.
            var stale = new SensorReading(new SensorDescriptor
            {
                Id = "mock:cpu:lost", Name = "CPU Core #2", Component = ComponentType.Cpu,
                ComponentName = "CPU", Kind = SensorKind.Temperature, Unit = "°C", Source = SensorSources.Mock,
            });
            stale.Update(null, DataAvailability.Stale, DateTimeOffset.UtcNow - TimeSpan.FromMinutes(5));
            list.Add(stale);
        }
        _log?.LogDebug("Mock sensors built for {Scenario}: {Count}", ActiveScenario, list.Count);
        return list;
    }
}
