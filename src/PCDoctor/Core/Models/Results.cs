using System.Text.Json.Serialization;

namespace PCDoctor.Core.Models;

/// <summary>Результат одной сцены 3D-бенчмарка.</summary>
public sealed class SceneResult
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Frames { get; set; }
    public double DurationSec { get; set; }
    public double AvgFps { get; set; }
    public double Low1Fps { get; set; }
    public double Low01Fps { get; set; }
    public double MinFps { get; set; }
    public double MaxFps { get; set; }
    public double AvgFrameTimeMs { get; set; }
    public double P99FrameTimeMs { get; set; }
    /// <summary>Нестабильность кадров (стандартное отклонение frametime), мс.</summary>
    public double FrameTimeStdDevMs { get; set; }
    /// <summary>Прореженный график frametime для отображения (мс).</summary>
    public List<double> FrameTimeGraph { get; set; } = new();
}

/// <summary>Результат 3D-бенчмарка (дочерний процесс пишет его в JSON).</summary>
public sealed class GpuBenchResult
{
    public bool Success { get; set; }
    public bool Aborted { get; set; }
    public string? Error { get; set; }
    public string Renderer { get; set; } = "";
    public string GlVersion { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Fullscreen { get; set; }
    public List<SceneResult> Scenes { get; set; } = new();

    [JsonIgnore]
    public double AvgFps => Scenes.Count == 0 ? 0 : Scenes.Average(s => s.AvgFps);

    [JsonIgnore]
    public double AvgLow1 => Scenes.Count == 0 ? 0 : Scenes.Average(s => s.Low1Fps);

    /// <summary>Итоговые «очки» — среднее геометрическое FPS сцен × 10.</summary>
    [JsonIgnore]
    public double Score
    {
        get
        {
            if (Scenes.Count == 0) return 0;
            double logSum = Scenes.Sum(s => Math.Log(Math.Max(1, s.AvgFps)));
            return Math.Round(Math.Exp(logSum / Scenes.Count) * 10);
        }
    }
}

/// <summary>Сводка температур/частот за период нагрузки.</summary>
public sealed class ThermalSummary
{
    public double? CpuTempAvg { get; set; }
    public double? CpuTempMax { get; set; }
    public double? CpuTempIdle { get; set; }
    public double? CpuClockAvg { get; set; }
    public double? CpuClockMin { get; set; }
    public double? CpuLoadAvg { get; set; }
    public double? CpuPowerAvg { get; set; }
    public double? GpuTempAvg { get; set; }
    public double? GpuTempMax { get; set; }
    public double? GpuTempIdle { get; set; }
    public double? GpuHotSpotMax { get; set; }
    public double? GpuClockAvg { get; set; }
    public double? GpuClockMin { get; set; }
    public double? GpuLoadAvg { get; set; }
    public double? GpuPowerAvg { get; set; }
    public double? GpuFanAvg { get; set; }
    public double? GpuFanMax { get; set; }
    public bool GpuThermalThrottle { get; set; }
    public bool GpuPowerThrottle { get; set; }
    public int Samples { get; set; }
}

public enum Grade { Excellent, Good, Fair, Poor, Critical, Unknown }

/// <summary>Оценка (охлаждение/работа) с пояснением.</summary>
public sealed class Rating
{
    public int Score { get; set; }
    public Grade Grade { get; set; } = Grade.Unknown;
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> Details { get; set; } = new();
    public List<string> Recommendations { get; set; } = new();

    public static Grade FromScore(int score) => score switch
    {
        >= 90 => Grade.Excellent,
        >= 75 => Grade.Good,
        >= 55 => Grade.Fair,
        >= 35 => Grade.Poor,
        _ => Grade.Critical,
    };

    public static string GradeText(Grade g) => g switch
    {
        Grade.Excellent => "Отлично",
        Grade.Good => "Хорошо",
        Grade.Fair => "Удовлетворительно",
        Grade.Poor => "Плохо",
        Grade.Critical => "Критично",
        _ => "Нет данных",
    };

    [JsonIgnore]
    public string GradeName => GradeText(Grade);
}

public sealed class CpuBenchResult
{
    public double SingleThreadScore { get; set; }
    public double MultiThreadScore { get; set; }
    public int Threads { get; set; }
    public double Scaling => SingleThreadScore > 0 ? MultiThreadScore / SingleThreadScore : 0;
}

public sealed class MemoryBenchResult
{
    public double ReadGBs { get; set; }
    public double WriteGBs { get; set; }
    public double CopyGBs { get; set; }
    public double LatencyNs { get; set; }
    public double TheoreticalGBs { get; set; }
}

public sealed class DiskBenchResult
{
    public string Drive { get; set; } = "";
    public string Model { get; set; } = "";
    public string MediaType { get; set; } = "";
    public double SeqWriteMBs { get; set; }
    public double SeqReadMBs { get; set; }
    public double Random4KReadMBs { get; set; }
    public double Random4KIops { get; set; }
    public double? Temperature { get; set; }
    public string? Health { get; set; }
    public double FreePercent { get; set; }
}

public sealed class ComponentReport
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public Rating Performance { get; set; } = new();
    public Rating? Cooling { get; set; }
    public ThermalSummary? Thermals { get; set; }
    public Dictionary<string, string> Metrics { get; set; } = new();
}

/// <summary>Игровой тест: FPS + температуры за время теста.</summary>
public sealed class GamingTestResult
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public GpuBenchResult Bench { get; set; } = new();
    public ThermalSummary Thermals { get; set; } = new();
    public List<SensorSample> Samples { get; set; } = new();
}

/// <summary>Полная сессия: до → компоненты → оптимизация → после.</summary>
public sealed class TestSession
{
    public string Id { get; set; } = DateTime.Now.ToString("yyyyMMdd-HHmmss");
    public DateTime Started { get; set; } = DateTime.Now;
    public string Preset { get; set; } = "Standard";
    public GamingTestResult? Before { get; set; }
    public GamingTestResult? After { get; set; }
    public List<ComponentReport> Components { get; set; } = new();
    public List<string> AppliedTweaks { get; set; } = new();
    public List<string> Log { get; set; } = new();
    public int Stage { get; set; }
    public bool RebootPending { get; set; }
    public CpuBenchResult? CpuBefore { get; set; }
    public CpuBenchResult? CpuAfter { get; set; }
}

public sealed class SensorSample
{
    public double T { get; set; }
    public double? CpuTemp { get; set; }
    public double? CpuLoad { get; set; }
    public double? CpuClock { get; set; }
    public double? CpuPower { get; set; }
    public double? GpuTemp { get; set; }
    public double? GpuHotSpot { get; set; }
    public double? GpuLoad { get; set; }
    public double? GpuClock { get; set; }
    public double? GpuMemClock { get; set; }
    public double? GpuPower { get; set; }
    public double? GpuFan { get; set; }
    public double? GpuFanRpm { get; set; }
    public double? RamLoad { get; set; }
    public double? RamUsedGb { get; set; }
    public bool GpuThermalThrottle { get; set; }
    public bool GpuPowerThrottle { get; set; }
}
