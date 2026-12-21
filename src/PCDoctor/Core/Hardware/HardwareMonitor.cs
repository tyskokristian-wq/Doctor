using System.Diagnostics;
using System.Globalization;
using System.Management;
using LibreHardwareMonitor.Hardware;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Hardware;

public sealed class FanReading
{
    public string Name { get; init; } = "";
    public double Rpm { get; init; }
}

/// <summary>Мгновенный срез показаний датчиков.</summary>
public sealed class SensorSnapshot
{
    public DateTime Time { get; init; } = DateTime.Now;
    public double? CpuTemp { get; init; }
    public double? CpuLoad { get; init; }
    public double? CpuClock { get; init; }
    public double? CpuPower { get; init; }
    public double[] CoreTemps { get; init; } = Array.Empty<double>();
    public double? GpuTemp { get; init; }
    public double? GpuHotSpot { get; init; }
    public double? GpuLoad { get; init; }
    public double? GpuClock { get; init; }
    public double? GpuMemClock { get; init; }
    public double? GpuPower { get; init; }
    public double? GpuFan { get; init; }
    public double? GpuFanRpm { get; init; }
    public double? GpuVramUsedMb { get; init; }
    public double? RamLoad { get; init; }
    public double? RamUsedGb { get; init; }
    public double? RamAvailGb { get; init; }
    public List<(string Name, double Temp)> DiskTemps { get; init; } = new();
    public List<FanReading> Fans { get; init; } = new();
    public bool GpuThermalThrottle { get; init; }
    public bool GpuPowerThrottle { get; init; }
}

/// <summary>Сбор показаний датчиков (LibreHardwareMonitor + nvidia-smi + WMI) в фоне.</summary>
public sealed class HardwareMonitor : IDisposable
{
    private static readonly Lazy<HardwareMonitor> LazyInstance = new(() => new HardwareMonitor());
    public static HardwareMonitor Instance => LazyInstance.Value;

    private readonly Computer _computer;
    private readonly object _sync = new();
    private Thread? _thread;
    private volatile bool _running;
    private readonly List<SensorRecorder> _recorders = new();
    private (bool thermal, bool power) _nvThrottle;
    private DateTime _lastNvQuery = DateTime.MinValue;
    private bool _wmiTempTried;
    private bool _wmiTempAvailable;

    public SensorSnapshot Current { get; private set; } = new();
    public bool IsOpen { get; private set; }
    public bool CpuTempAvailable { get; private set; }
    public string? InitError { get; private set; }

    public event Action<SensorSnapshot>? Updated;

    public int IntervalMs { get; set; } = 1000;

    private HardwareMonitor()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = true,
            IsControllerEnabled = true,
        };
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "HardwareMonitor", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Loop()
    {
        try
        {
            _computer.Open();
            IsOpen = true;
        }
        catch (Exception ex)
        {
            InitError = ex.Message;
            Log.Error("Не удалось инициализировать датчики", ex);
        }

        while (_running)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var snap = Read();
                Current = snap;
                lock (_sync)
                {
                    foreach (var r in _recorders) r.Add(snap);
                }
                Updated?.Invoke(snap);
            }
            catch (Exception ex)
            {
                Log.Error("Ошибка чтения датчиков", ex);
            }
            var wait = IntervalMs - (int)sw.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep(wait);
        }
    }

    private SensorSnapshot Read()
    {
        double? cpuTemp = null, cpuLoad = null, cpuClock = null, cpuPower = null;
        double? gpuTemp = null, gpuHot = null, gpuLoad = null, gpuClock = null, gpuMem = null, gpuPower = null, gpuFan = null, gpuFanRpm = null, vram = null;
        double? ramLoad = null, ramUsed = null, ramAvail = null;
        var coreTemps = new List<double>();
        var diskTemps = new List<(string, double)>();
        var fans = new List<FanReading>();
        bool gpuFound = false;

        if (IsOpen)
        {
            foreach (var hw in _computer.Hardware)
            {
                try { hw.Update(); } catch { continue; }
                foreach (var sub in hw.SubHardware)
                {
                    try { sub.Update(); } catch { }
                }

                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu:
                    {
                        var temps = hw.Sensors.Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue).ToList();
                        var pkg = temps.FirstOrDefault(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                                  ?? temps.FirstOrDefault(s => s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase))
                                  ?? temps.FirstOrDefault(s => s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase))
                                  ?? temps.FirstOrDefault(s => s.Name.Contains("Average", StringComparison.OrdinalIgnoreCase))
                                  ?? temps.FirstOrDefault();
                        if (pkg?.Value is > 0 and < 130) cpuTemp ??= pkg.Value;
                        coreTemps.AddRange(temps
                            .Where(s => s.Name.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase) && !s.Name.Contains("Distance"))
                            .Select(s => (double)s.Value!.Value));

                        var load = hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase));
                        if (load?.Value != null) cpuLoad ??= load.Value;

                        var clocks = hw.Sensors.Where(s => s.SensorType == SensorType.Clock && s.Value is > 0 &&
                                                           s.Name.StartsWith("CPU Core", StringComparison.OrdinalIgnoreCase) &&
                                                           !s.Name.Contains("Effective", StringComparison.OrdinalIgnoreCase))
                                               .Select(s => (double)s.Value!.Value).ToList();
                        if (clocks.Count > 0) cpuClock ??= clocks.Average();

                        var power = hw.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase));
                        if (power?.Value != null) cpuPower ??= power.Value;
                        break;
                    }
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel:
                    {
                        // Предпочитаем дискретную видеокарту
                        if (gpuFound && hw.HardwareType == HardwareType.GpuIntel) break;
                        if (hw.HardwareType != HardwareType.GpuIntel) gpuFound = true;

                        gpuTemp = Pick(hw, SensorType.Temperature, "GPU Core") ?? Pick(hw, SensorType.Temperature, null);
                        gpuHot = Pick(hw, SensorType.Temperature, "Hot Spot");
                        gpuLoad = Pick(hw, SensorType.Load, "GPU Core") ?? Pick(hw, SensorType.Load, "D3D 3D");
                        gpuClock = Pick(hw, SensorType.Clock, "GPU Core");
                        gpuMem = Pick(hw, SensorType.Clock, "GPU Memory");
                        gpuPower = Pick(hw, SensorType.Power, "GPU Package") ?? Pick(hw, SensorType.Power, "GPU Power") ?? Pick(hw, SensorType.Power, null);
                        gpuFan = Pick(hw, SensorType.Control, "GPU Fan") ?? Pick(hw, SensorType.Control, null);
                        gpuFanRpm = Pick(hw, SensorType.Fan, "GPU Fan") ?? Pick(hw, SensorType.Fan, null);
                        vram = Pick(hw, SensorType.SmallData, "GPU Memory Used") ?? Pick(hw, SensorType.SmallData, "D3D Dedicated Memory Used");
                        break;
                    }
                    case HardwareType.Memory:
                    {
                        // В новых версиях есть и «Virtual Memory» — берём физическую
                        if (hw.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) break;
                        ramLoad ??= Pick(hw, SensorType.Load, "Memory");
                        ramUsed ??= Pick(hw, SensorType.Data, "Memory Used") ?? Pick(hw, SensorType.Data, "Used");
                        ramAvail ??= Pick(hw, SensorType.Data, "Memory Available") ?? Pick(hw, SensorType.Data, "Available");
                        break;
                    }
                    case HardwareType.Storage:
                    {
                        var t = Pick(hw, SensorType.Temperature, null);
                        if (t is > 0 and < 120) diskTemps.Add((hw.Name, t.Value));
                        break;
                    }
                    case HardwareType.Motherboard:
                    {
                        foreach (var sub in hw.SubHardware)
                        {
                            foreach (var s in sub.Sensors.Where(s => s.SensorType == SensorType.Fan && s.Value is > 50))
                                fans.Add(new FanReading { Name = s.Name, Rpm = s.Value!.Value });
                        }
                        break;
                    }
                }
            }
        }

        if (cpuTemp == null) cpuTemp = ReadWmiThermalZone();
        CpuTempAvailable = cpuTemp != null;

        if (cpuLoad == null) cpuLoad = ReadPerfCpuLoad();

        // Причины троттлинга NVIDIA — только во время записи (запуск nvidia-smi не бесплатен)
        bool recording;
        lock (_sync) recording = _recorders.Count > 0;
        if (recording && (DateTime.Now - _lastNvQuery).TotalSeconds >= 2 && NvidiaSmi.IsAvailable)
        {
            _lastNvQuery = DateTime.Now;
            _nvThrottle = NvidiaSmi.QueryThrottle();
        }
        else if (!recording)
        {
            _nvThrottle = (false, false);
        }

        return new SensorSnapshot
        {
            CpuTemp = Round(cpuTemp), CpuLoad = Round(cpuLoad), CpuClock = Round(cpuClock, 0), CpuPower = Round(cpuPower),
            CoreTemps = coreTemps.ToArray(),
            GpuTemp = Round(gpuTemp), GpuHotSpot = Round(gpuHot), GpuLoad = Round(gpuLoad), GpuClock = Round(gpuClock, 0),
            GpuMemClock = Round(gpuMem, 0), GpuPower = Round(gpuPower), GpuFan = Round(gpuFan), GpuFanRpm = Round(gpuFanRpm, 0),
            GpuVramUsedMb = Round(vram, 0),
            RamLoad = Round(ramLoad), RamUsedGb = Round(ramUsed, 2), RamAvailGb = Round(ramAvail, 2),
            DiskTemps = diskTemps, Fans = fans,
            GpuThermalThrottle = _nvThrottle.thermal, GpuPowerThrottle = _nvThrottle.power,
        };
    }

    private static double? Pick(IHardware hw, SensorType type, string? nameContains)
    {
        IEnumerable<ISensor> sensors = hw.Sensors.Where(s => s.SensorType == type && s.Value.HasValue && !float.IsNaN(s.Value.Value));
        if (nameContains != null)
            sensors = sensors.Where(s => s.Name.Contains(nameContains, StringComparison.OrdinalIgnoreCase));
        var sensor = sensors.FirstOrDefault();
        return sensor?.Value;
    }

    private static double? Round(double? v, int digits = 1) => v.HasValue ? Math.Round(v.Value, digits) : null;

    private double? ReadWmiThermalZone()
    {
        if (_wmiTempTried && !_wmiTempAvailable) return null;
        _wmiTempTried = true;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            double? max = null;
            foreach (ManagementObject mo in searcher.Get())
            {
                var kelvin10 = Convert.ToDouble(mo["CurrentTemperature"], CultureInfo.InvariantCulture);
                var c = kelvin10 / 10.0 - 273.15;
                if (c is > 5 and < 125) max = Math.Max(max ?? 0, c);
            }
            _wmiTempAvailable = max != null;
            return max;
        }
        catch
        {
            _wmiTempAvailable = false;
            return null;
        }
    }

    private PerformanceCounter? _cpuCounter;

    private double? ReadPerfCpuLoad()
    {
        try
        {
            _cpuCounter ??= new PerformanceCounter("Processor", "% Processor Time", "_Total");
            return _cpuCounter.NextValue();
        }
        catch { return null; }
    }

    /// <summary>Начать запись показаний (каждую секунду) до вызова Stop.</summary>
    public SensorRecorder StartRecording(string tag)
    {
        var r = new SensorRecorder(tag, this);
        lock (_sync) _recorders.Add(r);
        return r;
    }

    internal void StopRecording(SensorRecorder r)
    {
        lock (_sync) _recorders.Remove(r);
    }

    public void Dispose()
    {
        _running = false;
        try { _thread?.Join(2000); } catch { }
        try { _computer.Close(); } catch { }
    }
}

public sealed class SensorRecorder : IDisposable
{
    private readonly HardwareMonitor _owner;
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private readonly List<SensorSample> _samples = new();
    private bool _stopped;

    public string Tag { get; }

    internal SensorRecorder(string tag, HardwareMonitor owner)
    {
        Tag = tag;
        _owner = owner;
    }

    internal void Add(SensorSnapshot s)
    {
        lock (_samples)
        {
            _samples.Add(new SensorSample
            {
                T = Math.Round(_sw.Elapsed.TotalSeconds, 1),
                CpuTemp = s.CpuTemp, CpuLoad = s.CpuLoad, CpuClock = s.CpuClock, CpuPower = s.CpuPower,
                GpuTemp = s.GpuTemp, GpuHotSpot = s.GpuHotSpot, GpuLoad = s.GpuLoad, GpuClock = s.GpuClock,
                GpuMemClock = s.GpuMemClock, GpuPower = s.GpuPower, GpuFan = s.GpuFan, GpuFanRpm = s.GpuFanRpm,
                RamLoad = s.RamLoad, RamUsedGb = s.RamUsedGb,
                GpuThermalThrottle = s.GpuThermalThrottle, GpuPowerThrottle = s.GpuPowerThrottle,
            });
        }
    }

    public List<SensorSample> Samples
    {
        get { lock (_samples) return _samples.ToList(); }
    }

    public List<SensorSample> Stop()
    {
        if (!_stopped)
        {
            _stopped = true;
            _owner.StopRecording(this);
        }
        return Samples;
    }

    public void Dispose() => Stop();
}
