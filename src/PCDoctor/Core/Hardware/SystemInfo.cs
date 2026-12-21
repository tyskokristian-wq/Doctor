using System.Globalization;
using System.Management;
using Microsoft.Win32;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Hardware;

public sealed class RamModule
{
    public string Slot { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string PartNumber { get; set; } = "";
    public double CapacityGb { get; set; }
    public int RatedSpeed { get; set; }
    /// <summary>Частота XMP, угаданная по маркировке модуля (0 — неизвестно).</summary>
    public int XmpSpeed { get; set; }
    public int BestSpeed => Math.Max(RatedSpeed, XmpSpeed);
    public int ConfiguredSpeed { get; set; }
}

public sealed class DiskInfo
{
    public string Model { get; set; } = "";
    public string MediaType { get; set; } = "Неизвестно"; // HDD / SSD / NVMe SSD
    public string BusType { get; set; } = "";
    public double SizeGb { get; set; }
    public string Health { get; set; } = "";
    public List<string> DriveLetters { get; set; } = new();
    public bool IsSystem { get; set; }
}

public sealed class SystemInfo
{
    public string OsName { get; set; } = "";
    public int OsBuild { get; set; }
    public string OsDisplayVersion { get; set; } = "";
    public bool IsWindows11 => OsBuild >= 22000;

    public string CpuName { get; set; } = "";
    public int CpuCores { get; set; }
    public int CpuThreads { get; set; }
    public int CpuBaseMhz { get; set; }

    public string GpuName { get; set; } = "";
    public double GpuVramGb { get; set; }
    public string GpuDriverVersion { get; set; } = "";
    public DateTime? GpuDriverDate { get; set; }
    public bool IsDiscreteGpu => IsNvidia || GpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || GpuName.Contains("Arc", StringComparison.OrdinalIgnoreCase);
    public bool IsNvidia => GpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || GpuName.Contains("GeForce", StringComparison.OrdinalIgnoreCase);

    public string Motherboard { get; set; } = "";
    public string MotherboardProduct { get; set; } = "";
    public string BiosVersion { get; set; } = "";

    public List<RamModule> RamModules { get; set; } = new();
    public double RamTotalGb { get; set; }
    public int RamChannelsGuess => RamModules.Count >= 2 ? 2 : 1;
    /// <summary>Максимальная частота, на которую способны модули (по SPD или маркировке XMP).</summary>
    public int RamRatedSpeed => RamModules.Count == 0 ? 0 : RamModules.Min(m => m.BestSpeed);
    public bool RamXmpFromPartNumber => RamModules.Any(m => m.XmpSpeed > m.RatedSpeed);
    public int RamConfiguredSpeed => RamModules.Count == 0 ? 0 : RamModules.Min(m => m.ConfiguredSpeed > 0 ? m.ConfiguredSpeed : m.RatedSpeed);

    public List<DiskInfo> Disks { get; set; } = new();

    public string DisplayResolution { get; set; } = "";
    public int RefreshRate { get; set; }

    public string ActivePowerPlan { get; set; } = "";
    public NvidiaInfo? Nvidia { get; set; }

    private static SystemInfo? _cached;
    public static SystemInfo Current => _cached ??= Collect();
    public static void Refresh() => _cached = Collect();

    public static Task<SystemInfo> LoadAsync() => Task.Run(() => Current);

    private static SystemInfo Collect()
    {
        var info = new SystemInfo();
        Safe(() => CollectOs(info));
        Safe(() => CollectCpu(info));
        Safe(() => CollectGpu(info));
        Safe(() => CollectBoard(info));
        Safe(() => CollectRam(info));
        Safe(() => CollectDisks(info));
        Safe(() => CollectDisplay(info));
        Safe(() => info.ActivePowerPlan = GetActivePowerPlanName());
        Safe(() => info.Nvidia = NvidiaSmi.QueryInfo());
        if (info.Nvidia != null && string.IsNullOrEmpty(info.GpuName)) info.GpuName = info.Nvidia.Name;
        if (info.Nvidia?.MemoryTotalMb is > 0) info.GpuVramGb = Math.Round(info.Nvidia.MemoryTotalMb.Value / 1024.0, 1);
        return info;
    }

    private static void Safe(Action a)
    {
        try { a(); } catch (Exception ex) { Log.Error("Ошибка сбора сведений о системе", ex); }
    }

    private static IEnumerable<ManagementObject> Wmi(string query, string scope = @"root\CIMV2")
    {
        using var s = new ManagementObjectSearcher(scope, query);
        return s.Get().Cast<ManagementObject>().ToList();
    }

    private static string Str(ManagementObject mo, string prop) => (mo[prop]?.ToString() ?? "").Trim();

    private static double Num(ManagementObject mo, string prop)
    {
        var v = mo[prop];
        if (v == null) return 0;
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; }
    }

    private static void CollectOs(SystemInfo info)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        info.OsBuild = int.TryParse(key?.GetValue("CurrentBuildNumber")?.ToString(), out var b) ? b : Environment.OSVersion.Version.Build;
        info.OsDisplayVersion = key?.GetValue("DisplayVersion")?.ToString() ?? key?.GetValue("ReleaseId")?.ToString() ?? "";
        var product = key?.GetValue("ProductName")?.ToString() ?? "Windows";
        // В реестре Windows 11 до сих пор пишется «Windows 10»
        if (info.OsBuild >= 22000) product = product.Replace("Windows 10", "Windows 11");
        info.OsName = product;
    }

    private static void CollectCpu(SystemInfo info)
    {
        foreach (var mo in Wmi("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor"))
        {
            info.CpuName = Str(mo, "Name");
            info.CpuCores += (int)Num(mo, "NumberOfCores");
            info.CpuThreads += (int)Num(mo, "NumberOfLogicalProcessors");
            info.CpuBaseMhz = (int)Num(mo, "MaxClockSpeed");
        }
        if (info.CpuThreads == 0) info.CpuThreads = Environment.ProcessorCount;
    }

    private static void CollectGpu(SystemInfo info)
    {
        var gpus = Wmi("SELECT Name, AdapterRAM, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController").ToList();
        // Дискретная карта приоритетнее встроенной
        var gpu = gpus.FirstOrDefault(g => Str(g, "Name").Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
                                           Str(g, "Name").Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                                           Str(g, "Name").Contains("Radeon", StringComparison.OrdinalIgnoreCase))
                  ?? gpus.FirstOrDefault();
        if (gpu == null) return;
        info.GpuName = Str(gpu, "Name");
        info.GpuDriverVersion = Str(gpu, "DriverVersion");
        var date = Str(gpu, "DriverDate");
        if (date.Length >= 8 && DateTime.TryParseExact(date[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            info.GpuDriverDate = d;
        // AdapterRAM — 32-битное поле (максимум 4 ГБ), поэтому читаем точное значение из реестра
        info.GpuVramGb = Math.Round(Num(gpu, "AdapterRAM") / 1024 / 1024 / 1024, 1);
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls != null)
            {
                foreach (var sub in cls.GetSubKeyNames().Where(n => n.Length == 4))
                {
                    using var k = cls.OpenSubKey(sub);
                    if (k?.GetValue("DriverDesc")?.ToString() != info.GpuName) continue;
                    if (k.GetValue("HardwareInformation.qwMemorySize") is long q && q > 0)
                        info.GpuVramGb = Math.Round(q / 1024.0 / 1024 / 1024, 1);
                }
            }
        }
        catch { /* ignore */ }
        // Версия драйвера NVIDIA в формате 5xx.xx (из 31.0.15.xxxx)
        if (info.IsNvidia)
        {
            var parts = info.GpuDriverVersion.Split('.');
            if (parts.Length == 4 && parts[2].Length >= 1 && parts[3].Length == 4)
            {
                var tail = parts[2][^1..] + parts[3];
                info.GpuDriverVersion = $"{tail[..3]}.{tail[3..]} ({info.GpuDriverVersion})";
            }
        }
    }

    private static void CollectBoard(SystemInfo info)
    {
        foreach (var mo in Wmi("SELECT Manufacturer, Product FROM Win32_BaseBoard"))
        {
            info.MotherboardProduct = Str(mo, "Product");
            info.Motherboard = $"{Str(mo, "Manufacturer")} {Str(mo, "Product")}".Trim();
        }
        foreach (var mo in Wmi("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
            info.BiosVersion = Str(mo, "SMBIOSBIOSVersion");
    }

    private static void CollectRam(SystemInfo info)
    {
        foreach (var mo in Wmi("SELECT * FROM Win32_PhysicalMemory"))
        {
            var m = new RamModule
            {
                Slot = Str(mo, "DeviceLocator"),
                Manufacturer = Str(mo, "Manufacturer"),
                PartNumber = Str(mo, "PartNumber"),
                CapacityGb = Math.Round(Num(mo, "Capacity") / 1024 / 1024 / 1024, 1),
                RatedSpeed = (int)Num(mo, "Speed"),
            };
            try { m.ConfiguredSpeed = (int)Num(mo, "ConfiguredClockSpeed"); } catch { }
            m.XmpSpeed = SpeedFromPartNumber(m.PartNumber);
            info.RamModules.Add(m);
        }
        info.RamTotalGb = Math.Round(info.RamModules.Sum(m => m.CapacityGb), 1);
    }

    /// <summary>Kingston KHX2400…, Corsair …2400C16, G.Skill F4-2400C15…, Crucial BLS8G4D240… и т.п.</summary>
    public static int SpeedFromPartNumber(string part)
    {
        if (string.IsNullOrWhiteSpace(part)) return 0;
        int[] known = { 2133, 2400, 2666, 2800, 2933, 3000, 3200, 3466, 3600, 3733, 4000, 4266, 4400, 4800, 5200, 5600, 6000, 6400 };
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(part, @"(?<!\d)(\d{4})(?!\d)"))
            if (int.TryParse(m.Groups[1].Value, out var v) && known.Contains(v)) return v;
        // Crucial Ballistix: BLS8G4D240FSB → 2400, BL2K8G32C16U4B → 3200
        var c = System.Text.RegularExpressions.Regex.Match(part, @"4D(2[1-9]|3[0-6])\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (c.Success && int.TryParse(c.Groups[1].Value, out var d)) return d switch { 21 => 2133, 24 => 2400, 26 => 2666, 30 => 3000, 32 => 3200, 36 => 3600, _ => 0 };
        return 0;
    }

    private static void CollectDisks(SystemInfo info)
    {
        var systemDrive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd('\\').ToUpperInvariant();
        try
        {
            var scope = @"root\Microsoft\Windows\Storage";
            var physical = Wmi("SELECT DeviceId, FriendlyName, MediaType, BusType, Size, HealthStatus FROM MSFT_PhysicalDisk", scope).ToList();
            var partitions = Wmi("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", scope).ToList();
            foreach (var pd in physical)
            {
                var id = Str(pd, "DeviceId");
                var bus = (int)Num(pd, "BusType");
                var media = (int)Num(pd, "MediaType");
                var disk = new DiskInfo
                {
                    Model = Str(pd, "FriendlyName"),
                    SizeGb = Math.Round(Num(pd, "Size") / 1e9),
                    BusType = bus switch { 17 => "NVMe", 11 => "SATA", 7 => "USB", 8 => "RAID", 10 => "SAS", _ => bus.ToString() },
                    MediaType = media switch { 3 => "HDD", 4 => bus == 17 ? "NVMe SSD" : "SSD", _ => bus == 17 ? "NVMe SSD" : "Неизвестно" },
                    Health = (int)Num(pd, "HealthStatus") switch { 0 => "Исправен", 1 => "Предупреждение", 2 => "Неисправен", _ => "Неизвестно" },
                };
                foreach (var p in partitions.Where(p => Num(p, "DiskNumber").ToString(CultureInfo.InvariantCulture) == id))
                {
                    var ch = p["DriveLetter"];
                    if (ch is char c && c != '\0') disk.DriveLetters.Add($"{c}:");
                    else if (ch is ushort u && u != 0) disk.DriveLetters.Add($"{(char)u}:");
                }
                disk.IsSystem = disk.DriveLetters.Any(l => l.Equals(systemDrive, StringComparison.OrdinalIgnoreCase));
                info.Disks.Add(disk);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("MSFT_PhysicalDisk недоступен: " + ex.Message);
            foreach (var mo in Wmi("SELECT Model, Size, MediaType FROM Win32_DiskDrive"))
                info.Disks.Add(new DiskInfo { Model = Str(mo, "Model"), SizeGb = Math.Round(Num(mo, "Size") / 1e9) });
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct DEVMODE
    {
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

    private static void CollectDisplay(SystemInfo info)
    {
        try
        {
            var dm = new DEVMODE { dmDeviceName = "", dmFormName = "" };
            dm.dmSize = (short)System.Runtime.InteropServices.Marshal.SizeOf<DEVMODE>();
            if (EnumDisplaySettings(null, -1 /* ENUM_CURRENT_SETTINGS */, ref dm) && dm.dmPelsWidth > 0)
            {
                info.DisplayResolution = $"{dm.dmPelsWidth}×{dm.dmPelsHeight}";
                if (dm.dmDisplayFrequency > 1) info.RefreshRate = dm.dmDisplayFrequency;
                if (info.RefreshRate > 0) return;
            }
        }
        catch { /* fallback to WMI */ }

        foreach (var mo in Wmi("SELECT CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController"))
        {
            var w = (int)Num(mo, "CurrentHorizontalResolution");
            if (w <= 0) continue;
            if (string.IsNullOrEmpty(info.DisplayResolution)) info.DisplayResolution = $"{w}×{(int)Num(mo, "CurrentVerticalResolution")}";
            var hz = (int)Num(mo, "CurrentRefreshRate");
            if (hz > 1) info.RefreshRate = Math.Max(info.RefreshRate, hz);
        }
    }

    public static string GetActivePowerPlanName()
    {
        var r = Shell.Run(Shell.System32("powercfg.exe"), "/getactivescheme", 10000);
        // "GUID схемы питания: xxxxxxxx-...  (Высокая производительность)"
        var start = r.Output.IndexOf('(');
        var end = r.Output.LastIndexOf(')');
        return start >= 0 && end > start ? r.Output[(start + 1)..end] : r.Output.Trim();
    }

    public double SystemDriveFreePercent()
    {
        try
        {
            var d = new DriveInfo(Environment.GetEnvironmentVariable("SystemDrive") ?? "C:");
            return Math.Round(100.0 * d.AvailableFreeSpace / d.TotalSize, 1);
        }
        catch { return 100; }
    }

    public DiskInfo? SystemDisk => Disks.FirstOrDefault(d => d.IsSystem) ?? Disks.FirstOrDefault();
}
