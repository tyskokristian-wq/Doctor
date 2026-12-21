using System.Globalization;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Hardware;

public sealed class NvidiaInfo
{
    public string Name { get; set; } = "";
    public string Driver { get; set; } = "";
    public int? PcieGenCurrent { get; set; }
    public int? PcieGenMax { get; set; }
    public int? PcieWidthCurrent { get; set; }
    public int? PcieWidthMax { get; set; }
    public double? PowerLimit { get; set; }
    public double? PowerDefaultLimit { get; set; }
    public double? MaxGraphicsClock { get; set; }
    public double? MaxMemoryClock { get; set; }
    public double? MemoryTotalMb { get; set; }
    public string? VBios { get; set; }
}

/// <summary>Обёртка над nvidia-smi (ставится вместе с драйвером NVIDIA).</summary>
public static class NvidiaSmi
{
    private static string? _path;
    private static bool _searched;
    private static bool _eventReasonsSupported = true;

    public static string? Path
    {
        get
        {
            if (_searched) return _path;
            _searched = true;
            var candidates = new[]
            {
                System.IO.Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"),
                System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
            };
            _path = candidates.FirstOrDefault(File.Exists);
            return _path;
        }
    }

    public static bool IsAvailable => Path != null;

    private static string[]? Query(string fields)
    {
        if (Path == null) return null;
        var r = Shell.Run(Path, $"--query-gpu={fields} --format=csv,noheader,nounits", 8000, utf8: true);
        if (r.ExitCode != 0 || string.IsNullOrWhiteSpace(r.Output)) return null;
        var line = r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
        return line.Split(',').Select(x => x.Trim()).ToArray();
    }

    public static (bool thermal, bool power) QueryThrottle()
    {
        try
        {
            string prefix = _eventReasonsSupported ? "clocks_event_reasons" : "clocks_throttle_reasons";
            var v = Query($"{prefix}.hw_thermal_slowdown,{prefix}.sw_thermal_slowdown,{prefix}.sw_power_cap");
            if (v == null && _eventReasonsSupported)
            {
                _eventReasonsSupported = false;
                return QueryThrottle();
            }
            if (v == null || v.Length < 3) return (false, false);
            static bool Active(string s) => s.Equals("Active", StringComparison.OrdinalIgnoreCase);
            return (Active(v[0]) || Active(v[1]), Active(v[2]));
        }
        catch
        {
            return (false, false);
        }
    }

    public static NvidiaInfo? QueryInfo()
    {
        try
        {
            var v = Query("name,driver_version,pcie.link.gen.current,pcie.link.gen.max,pcie.link.width.current,pcie.link.width.max," +
                          "power.limit,power.default_limit,clocks.max.graphics,clocks.max.memory,memory.total,vbios_version");
            if (v == null || v.Length < 12) return null;
            return new NvidiaInfo
            {
                Name = v[0], Driver = v[1],
                PcieGenCurrent = Int(v[2]), PcieGenMax = Int(v[3]), PcieWidthCurrent = Int(v[4]), PcieWidthMax = Int(v[5]),
                PowerLimit = Dbl(v[6]), PowerDefaultLimit = Dbl(v[7]), MaxGraphicsClock = Dbl(v[8]), MaxMemoryClock = Dbl(v[9]),
                MemoryTotalMb = Dbl(v[10]), VBios = v[11],
            };
        }
        catch
        {
            return null;
        }
    }

    private static int? Int(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
    private static double? Dbl(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}
