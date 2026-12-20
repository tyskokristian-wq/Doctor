using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Wmi;

namespace PCDoctorPro.Hardware.Providers;

/// <summary>Static hardware inventory via WMI/CIM. Read-only; never modifies the system.</summary>
[SupportedOSPlatform("windows")]
public sealed class WmiHardwareProvider : IHardwareProvider
{
    private readonly ILogger<WmiHardwareProvider> _log;
    public string ProviderName => "WMI";
    public int Priority => 100;
    public bool IsAvailable => OperatingSystem.IsWindows();

    public WmiHardwareProvider(ILogger<WmiHardwareProvider> log) => _log = log;

    public Task<SystemInfo> GetSystemInfoAsync(CancellationToken ct = default)
    {
        var os = WmiHelper.Query("SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem", log: _log).FirstOrDefault();
        var cs = WmiHelper.Query("SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem", log: _log).FirstOrDefault();
        var chassis = WmiHelper.Query("SELECT ChassisTypes FROM Win32_SystemEnclosure", log: _log).FirstOrDefault();
        var (chassisKind, isLaptop) = ClassifyChassis(chassis);
        var info = new SystemInfo
        {
            MachineName = Environment.MachineName,
            OsName = os is null ? Environment.OSVersion.VersionString : WmiHelper.GetString(os, "Caption") ?? Environment.OSVersion.VersionString,
            OsVersion = os is null ? Environment.OSVersion.Version.ToString() : WmiHelper.GetString(os, "Version") ?? "",
            OsBuild = os is null ? "" : WmiHelper.GetString(os, "BuildNumber") ?? "",
            Is64Bit = Environment.Is64BitOperatingSystem,
            SystemManufacturer = cs is null ? null : WmiHelper.GetString(cs, "Manufacturer"),
            SystemModel = cs is null ? null : WmiHelper.GetString(cs, "Model"),
            Chassis = chassisKind,
            IsLaptop = isLaptop,
            IsAdministrator = AdminHelper.IsAdministrator(),
            AppVersion = AppVersionHelper.Version,
            CollectedAtUtc = DateTimeOffset.UtcNow
        };
        return Task.FromResult(info);
    }

    public Task<CpuInfo> GetCpuInfoAsync(CancellationToken ct = default)
    {
        var row = WmiHelper.Query("SELECT Manufacturer, Name, Architecture, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, CurrentClockSpeed, L2CacheSize, L3CacheSize, SocketDesignation, Caption, VirtualizationFirmwareEnabled FROM Win32_Processor", log: _log).FirstOrDefault();
        if (row is null) return Task.FromResult(new CpuInfo { Name = "Unknown CPU" });
        var name = WmiHelper.GetString(row, "Name") ?? "Unknown CPU";
        var arch = WmiHelper.GetUint(row, "Architecture") switch { 0 => "x86", 1 => "MIPS", 2 => "Alpha", 3 => "PowerPC", 5 => "ARM", 6 => "Itanium", 9 => "x64", 12 => "ARM64", _ => "Unknown" };
        var info = new CpuInfo
        {
            Vendor = WmiHelper.GetString(row, "Manufacturer") ?? "",
            Name = name,
            Architecture = arch,
            Socket = WmiHelper.GetString(row, "SocketDesignation"),
            PhysicalCores = (int)(WmiHelper.GetUint(row, "NumberOfCores") ?? (uint)Environment.ProcessorCount),
            LogicalProcessors = (int)(WmiHelper.GetUint(row, "NumberOfLogicalProcessors") ?? (uint)Environment.ProcessorCount),
            BaseClockMhz = WmiHelper.GetUint(row, "MaxClockSpeed"),
            MaxClockMhz = WmiHelper.GetUint(row, "MaxClockSpeed"),
            L2CacheBytes = (long?)(WmiHelper.GetUint(row, "L2CacheSize") * 1024),
            L3CacheBytes = (long?)(WmiHelper.GetUint(row, "L3CacheSize") * 1024),
            VirtualizationEnabled = WmiHelper.GetBool(row, "VirtualizationFirmwareEnabled"),
            IsMobile = name.Contains("U ", StringComparison.OrdinalIgnoreCase) || name.Contains("Mobile", StringComparison.OrdinalIgnoreCase) || name.Contains("H ", StringComparison.OrdinalIgnoreCase),
            Instructions = DetectInstructions(),
        };
        // Best-effort TjMax lookup from local database (documented values).
        var tj = TjMaxDatabase.Lookup(name);
        return Task.FromResult(info with { TjMaxCelsius = tj?.LimitC, TjMaxSource = tj is null ? ThermalLimitSource.Unknown : ThermalLimitSource.LocalDatabase });
    }

    public Task<IReadOnlyList<GpuInfo>> GetGpuInfoAsync(CancellationToken ct = default)
    {
        var rows = WmiHelper.Query("SELECT Name, AdapterRAM, DriverVersion, DriverDate, PNPDeviceID, VideoMemoryType, CurrentHorizontalResolution FROM Win32_VideoController", log: _log);
        var list = new List<GpuInfo>();
        var index = 0;
        foreach (var row in rows)
        {
            var name = WmiHelper.GetString(row, "Name") ?? $"GPU {index}";
            var vendor = ClassifyGpuVendor(name);
            var ram = WmiHelper.GetUlong(row, "AdapterRAM");
            // AdapterRAM is unreliable for >4GB (uint overflow in driver); keep nullable.
            if (ram is > 0 and < 1024 * 1024) ram = null;
            list.Add(new GpuInfo
            {
                Index = index++,
                Vendor = vendor,
                VendorName = vendor.ToString(),
                Name = name,
                IsIntegrated = IsIntegratedName(name),
                IsSoftwareAdapter = name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Microsoft Remote", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("LLM", StringComparison.OrdinalIgnoreCase),
                DedicatedMemoryBytes = ram,
                DriverVersion = WmiHelper.GetString(row, "DriverVersion"),
                DriverDate = WmiHelper.GetDate(row, "DriverDate"),
                PnpDeviceId = WmiHelper.GetString(row, "PNPDeviceID"),
            });
        }
        return Task.FromResult<IReadOnlyList<GpuInfo>>(list);
    }

    public Task<MemoryInfo> GetMemoryInfoAsync(CancellationToken ct = default)
    {
        var rows = WmiHelper.Query("SELECT Manufacturer, PartNumber, SerialNumber, Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType, FormFactor, DeviceLocator FROM Win32_PhysicalMemory", log: _log);
        var modules = new List<MemoryModuleInfo>();
        foreach (var row in rows)
        {
            modules.Add(new MemoryModuleInfo
            {
                Slot = WmiHelper.GetString(row, "DeviceLocator") ?? "",
                Manufacturer = WmiHelper.GetString(row, "Manufacturer"),
                PartNumber = WmiHelper.GetString(row, "PartNumber"),
                SerialNumber = WmiHelper.GetString(row, "SerialNumber"),
                CapacityBytes = WmiHelper.GetUlong(row, "Capacity") ?? 0,
                SpeedMtps = WmiHelper.GetUint(row, "Speed"),
                ConfiguredSpeedMtps = WmiHelper.GetUint(row, "ConfiguredClockSpeed"),
                Technology = ClassifyMemory(WmiHelper.GetUshort(row, "SMBIOSMemoryType")),
            });
        }
        NativeMemoryStatus.Get(out var total, out var avail);
        var usedPct = total > 0 ? (double)(total - avail) / total * 100 : 0;
        var slots = WmiHelper.Query("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray", log: _log).FirstOrDefault();
        return Task.FromResult(new MemoryInfo
        {
            TotalBytes = total,
            AvailableBytes = avail,
            UsedPercent = usedPct,
            Technology = modules.Select(m => m.Technology).FirstOrDefault(t => t != MemoryTechnology.Unknown),
            SpeedMtps = modules.Select(m => m.ConfiguredSpeedMtps ?? m.SpeedMtps).FirstOrDefault(s => s is > 0),
            SlotCount = (int)(WmiHelper.GetUshort(slots ?? new Dictionary<string, object?>(), "MemoryDevices") ?? (ushort)modules.Count),
            PopulatedSlots = modules.Count,
            Modules = modules,
        });
    }

    public Task<IReadOnlyList<StorageInfo>> GetStorageInfoAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<StorageInfo>>(StorageReader.Read(_log));

    public Task<MotherboardInfo> GetMotherboardInfoAsync(CancellationToken ct = default)
    {
        var board = WmiHelper.Query("SELECT Manufacturer, Product, Version, SerialNumber FROM Win32_BaseBoard", log: _log).FirstOrDefault();
        var bios = WmiHelper.Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS", log: _log).FirstOrDefault();
        bool? uefi = FirmwareHelper.IsUefi();
        bool? sb = null;
        try
        {
            var rows = WmiHelper.Query("SELECT SecureBoot FROM Win32_ComputerSystem", log: _log);
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
        sb = SecureBootHelper.Query(_log);
        return Task.FromResult(new MotherboardInfo
        {
            Manufacturer = board is null ? "" : WmiHelper.GetString(board, "Manufacturer") ?? "",
            Product = board is null ? "" : WmiHelper.GetString(board, "Product") ?? "",
            Version = board is null ? null : WmiHelper.GetString(board, "Version"),
            SerialNumber = board is null ? null : WmiHelper.GetString(board, "SerialNumber"),
            BiosVendor = bios is null ? "" : WmiHelper.GetString(bios, "Manufacturer") ?? "",
            BiosVersion = bios is null ? "" : WmiHelper.GetString(bios, "SMBIOSBIOSVersion") ?? "",
            BiosDate = bios is null ? null : WmiHelper.GetDate(bios, "ReleaseDate"),
            IsUefi = uefi,
            SecureBootEnabled = sb,
            TpmStatus = TpmHelper.Query(_log),
        });
    }

    public Task<BatteryInfo?> GetBatteryInfoAsync(CancellationToken ct = default)
        => Task.FromResult(BatteryReader.Read(_log));

    private static (ChassisKind kind, bool laptop) ClassifyChassis(Dictionary<string, object?>? row)
    {
        if (row is null || !row.TryGetValue("ChassisTypes", out var v) || v is not ushort[] arr || arr.Length == 0)
            return (ChassisKind.Unknown, false);
        var t = arr[0];
        return t switch
        {
            3 or 4 or 5 or 6 or 7 or 13 or 15 or 16 => (ChassisKind.Desktop, false),
            8 or 9 or 10 or 11 or 12 or 14 or 18 or 21 => (ChassisKind.Laptop, true),
            23 or 24 or 25 or 26 or 27 or 28 or 29 or 30 or 31 or 32 => (ChassisKind.Server, false),
            _ => (ChassisKind.Other, t is 8 or 9 or 10),
        };
    }

    private static GpuVendor ClassifyGpuVendor(string name)
    {
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Nvidia;
        if (name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Amd;
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Intel;
        if (name.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Microsoft;
        return GpuVendor.Unknown;
    }

    private static bool IsIntegratedName(string name)
        => name.Contains("Intel", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Vega", StringComparison.OrdinalIgnoreCase)
        || (name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) && name.Contains("Graphics", StringComparison.OrdinalIgnoreCase))
        || name.Contains("Iris", StringComparison.OrdinalIgnoreCase)
        || name.Contains("UHD", StringComparison.OrdinalIgnoreCase);

    private static MemoryTechnology ClassifyMemory(ushort? type) => type switch
    {
        0x18 => MemoryTechnology.Ddr3,
        0x1A => MemoryTechnology.Ddr4,
        0x22 => MemoryTechnology.Ddr5,
        0x1C => MemoryTechnology.Lpddr3,
        0x1D => MemoryTechnology.Lpddr4,
        0x23 => MemoryTechnology.Lpddr5,
        _ => MemoryTechnology.Unknown,
    };

    private static IReadOnlyList<string> DetectInstructions()
    {
        var list = new List<string> { "x86-64" };
        try
        {
            if (System.Runtime.Intrinsics.X86.Sse.IsSupported) list.Add("SSE");
            if (System.Runtime.Intrinsics.X86.Sse2.IsSupported) list.Add("SSE2");
            if (System.Runtime.Intrinsics.X86.Sse3.IsSupported) list.Add("SSE3");
            if (System.Runtime.Intrinsics.X86.Ssse3.IsSupported) list.Add("SSSE3");
            if (System.Runtime.Intrinsics.X86.Sse41.IsSupported) list.Add("SSE4.1");
            if (System.Runtime.Intrinsics.X86.Sse42.IsSupported) list.Add("SSE4.2");
            if (System.Runtime.Intrinsics.X86.Avx.IsSupported) list.Add("AVX");
            if (System.Runtime.Intrinsics.X86.Avx2.IsSupported) list.Add("AVX2");
            if (System.Runtime.Intrinsics.X86.Popcnt.IsSupported) list.Add("POPCNT");
            if (System.Runtime.Intrinsics.X86.Aes.IsSupported) list.Add("AES-NI");
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
        return list;
    }
}
