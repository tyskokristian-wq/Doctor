using PCDoctor.Core.Hardware;
using PCDoctor.Core.Models;

namespace PCDoctor.Core.Analysis;

public enum Resolution { P1080, P1440, P2160 }

/// <summary>Конфигурация, для которой строится прогноз (можно менять для режима «что если»).</summary>
public sealed class PredictionConfig
{
    public string GpuName { get; set; } = "";
    public double GpuIndex { get; set; } = 100;
    public double VramGb { get; set; } = 6;
    public string CpuName { get; set; } = "";
    public double CpuIndex { get; set; } = 100;
    public int CpuThreads { get; set; } = 4;
    public double RamGb { get; set; } = 16;
    public int RamMhz { get; set; } = 2400;
    public bool DualChannel { get; set; } = true;
    public Resolution Resolution { get; set; } = Resolution.P1080;
    public bool Upscaling { get; set; }
    /// <summary>Поправка по состоянию системы (троттлинг и т.п.), 1 — норма.</summary>
    public double HealthFactor { get; set; } = 1.0;
    public bool GpuRecognized { get; set; } = true;
    public bool CpuRecognized { get; set; } = true;

    public PredictionConfig Clone() => (PredictionConfig)MemberwiseClone();
}

public sealed class PresetPrediction
{
    public Preset Preset { get; init; }
    public double Fps { get; init; }
    public double Low1 { get; init; }
    public bool CpuBound { get; init; }
    public bool VramShort { get; init; }
}

public sealed class GamePrediction
{
    public GameInfo Game { get; init; } = null!;
    public PresetPrediction[] Presets { get; init; } = Array.Empty<PresetPrediction>();
    public Preset? Recommended { get; init; }
    public string Bottleneck { get; init; } = "";
    public List<string> Notes { get; init; } = new();
    public string Verdict { get; init; } = "";
}

/// <summary>
/// Прогноз FPS: FPS по видеокарте (масштабируется GPU-индексом, разрешением, видеопамятью)
/// и FPS по процессору (CPU-индекс, потоки, частота и каналы памяти) сводятся «мягким минимумом».
/// Это оценка ±20–25%, а не замер.
/// </summary>
public static class FpsPredictor
{
    private static readonly double[] CpuPresetFactor = { 1.05, 1.0, 0.95, 0.9 };

    public static PredictionConfig FromSystem(SystemInfo sys, TestSession? session = null)
    {
        var cfg = new PredictionConfig();
        var gpu = GameDatabase.MatchGpu(sys.GpuName);
        cfg.GpuRecognized = gpu != null;
        cfg.GpuName = gpu?.Name ?? (string.IsNullOrEmpty(sys.GpuName) ? "Неизвестная видеокарта" : sys.GpuName);
        cfg.GpuIndex = gpu?.Index ?? 60;
        cfg.VramGb = sys.GpuVramGb > 0.5 ? sys.GpuVramGb : gpu?.VramGb ?? 4;

        var cpu = GameDatabase.MatchCpu(sys.CpuName);
        cfg.CpuRecognized = cpu != null;
        cfg.CpuName = cpu?.Name ?? sys.CpuName.Trim();
        cfg.CpuThreads = sys.CpuThreads > 0 ? sys.CpuThreads : cpu?.Threads ?? 4;
        cfg.CpuIndex = cpu?.Index ?? EstimateCpuIndex(sys);

        cfg.RamGb = sys.RamTotalGb > 0 ? sys.RamTotalGb : 16;
        cfg.RamMhz = sys.RamConfiguredSpeed > 0 ? sys.RamConfiguredSpeed : 2400;
        cfg.DualChannel = sys.RamModules.Count != 1;
        cfg.Resolution = sys.DisplayResolution.StartsWith("3840") ? Resolution.P2160 :
                         sys.DisplayResolution.StartsWith("2560") ? Resolution.P1440 : Resolution.P1080;

        // Поправка по результатам диагностики: троттлинг и плохое охлаждение снижают реальный FPS
        if (session != null)
        {
            var gpuRep = session.Components.FirstOrDefault(c => c.Key == "gpu");
            var cpuRep = session.Components.FirstOrDefault(c => c.Key == "cpu");
            double f = 1.0;
            if (gpuRep?.Thermals?.GpuThermalThrottle == true) f *= 0.93;
            if (cpuRep?.Cooling?.Grade is Grade.Poor or Grade.Critical) f *= 0.95;
            cfg.HealthFactor = f;
        }
        return cfg;
    }

    /// <summary>Грубая оценка для процессоров, которых нет в таблице.</summary>
    private static double EstimateCpuIndex(SystemInfo sys)
    {
        double clock = sys.CpuBaseMhz > 0 ? sys.CpuBaseMhz / 3400.0 : 1.0;
        double threads = sys.CpuThreads switch { <= 2 => 0.55, <= 4 => 1.0, <= 6 => 1.3, <= 8 => 1.5, <= 12 => 1.75, <= 16 => 1.95, _ => 2.1 };
        return Math.Round(100 * Math.Clamp(clock, 0.6, 1.4) * threads);
    }

    private static double ResolutionFactor(Resolution r) => r switch { Resolution.P1440 => 0.62, Resolution.P2160 => 0.33, _ => 1.0 };

    /// <summary>Множитель FPS по процессору от памяти: частота, каналы.</summary>
    public static double MemoryFactor(PredictionConfig c)
    {
        double speed = Math.Pow(Math.Clamp(c.RamMhz, 1600, 8000) / 2400.0, 0.3);
        double channels = c.DualChannel ? 1.0 : 0.82;
        return speed * channels;
    }

    public static GamePrediction Predict(GameInfo g, PredictionConfig c)
    {
        var presets = new PresetPrediction[4];
        double memF = MemoryFactor(c);
        double cpuBase = g.CpuFps * (c.CpuIndex / 100.0) * memF * c.HealthFactor;
        var notes = new List<string>();

        // Нехватка ОЗУ — фризы и подгрузки
        if (c.RamGb + 0.5 < g.RamGb)
        {
            cpuBase *= c.RamGb + 0.5 < g.RamGb / 2.0 ? 0.7 : 0.88;
            notes.Add($"Мало оперативной памяти: игре нужно {g.RamGb} ГБ, у вас {c.RamGb:0} ГБ — возможны фризы и долгие загрузки.");
        }

        bool fewThreads = c.CpuThreads <= 4;
        for (int i = 0; i < 4; i++)
        {
            double gpu = g.GpuFps[i] * (c.GpuIndex / 100.0) * ResolutionFactor(c.Resolution) * c.HealthFactor;
            if (c.Upscaling && g.UpscaleBoost > 1) gpu *= g.UpscaleBoost;

            double vramNeed = g.VramGb[i] * (c.Resolution switch { Resolution.P1440 => 1.15, Resolution.P2160 => 1.35, _ => 1.0 });
            bool vramShort = c.VramGb + 0.25 < vramNeed;
            if (vramShort) gpu *= vramNeed - c.VramGb > 1.5 ? 0.6 : 0.82;

            double cpu = cpuBase * CpuPresetFactor[i];
            // «Мягкий минимум»: рядом с границей обе части немного мешают друг другу
            const double k = 6;
            double fps = Math.Pow(Math.Pow(gpu, -k) + Math.Pow(cpu, -k), -1 / k);
            if (g.FpsCap > 0) fps = Math.Min(fps, g.FpsCap);

            bool cpuBound = cpu < gpu;
            double lowRatio = cpuBound ? 0.68 : 0.76;
            if (fewThreads && g.ThreadHungry) lowRatio -= 0.14;
            if (vramShort) lowRatio -= 0.12;
            presets[i] = new PresetPrediction
            {
                Preset = (Preset)i,
                Fps = Math.Round(fps),
                Low1 = Math.Round(fps * lowRatio),
                CpuBound = cpuBound,
                VramShort = vramShort,
            };
        }

        // Рекомендуемый пресет: самый высокий с ≥60 FPS (для тяжёлых одиночных игр — с ≥45)
        double target = g.FpsCap is > 0 and <= 60 ? Math.Min(55, g.FpsCap - 3) : 60;
        Preset? rec = presets.Where(p => p.Fps >= target).Select(p => (Preset?)p.Preset).LastOrDefault();
        rec ??= presets.Where(p => p.Fps >= 40).Select(p => (Preset?)p.Preset).LastOrDefault();
        rec ??= presets[0].Fps >= 28 ? Preset.Low : null;

        var mid = presets[(int)(rec ?? Preset.Low)];
        string bottleneck = mid.VramShort ? "Видеопамять" : mid.CpuBound ? "Процессор" : "Видеокарта";

        if (fewThreads && g.ThreadHungry)
            notes.Add($"Игре нужно 6+ потоков, у процессора {c.CpuThreads}: средний FPS терпимый, но будут просадки (1% low).");
        if (presets.Any(p => p.VramShort))
            notes.Add($"На высоких пресетах не хватает видеопамяти ({c.VramGb:0} ГБ) — снижайте качество текстур, иначе будут фризы.");
        if (!c.DualChannel && mid.CpuBound)
            notes.Add("Одноканальная память сильно режет FPS в этой игре — поставьте второй модуль.");
        if (presets[3].CpuBound && presets[0].CpuBound)
            notes.Add("Процессор ограничивает FPS на любых настройках: снижение графики почти не поможет, лучше поднять качество картинки.");
        if (g.UpscaleBoost > 1 && !c.Upscaling && (rec == null || rec == Preset.Low) && !mid.CpuBound)
            notes.Add($"Включите FSR/XeSS «Качество» — это даст примерно +{(g.UpscaleBoost - 1) * 100:0}% FPS.");
        if (!string.IsNullOrEmpty(g.Note)) notes.Add(g.Note);

        string verdict = rec switch
        {
            null => "Не потянет комфортно",
            _ when presets[(int)rec].Fps >= 60 => $"Комфортно на «{PresetName(rec.Value)}»",
            _ when presets[(int)rec].Fps >= 40 => $"Играбельно на «{PresetName(rec.Value)}»",
            _ => "На пределе (низкие)",
        };

        return new GamePrediction { Game = g, Presets = presets, Recommended = rec, Bottleneck = bottleneck, Notes = notes, Verdict = verdict };
    }

    public static List<GamePrediction> PredictAll(PredictionConfig c) => GameDatabase.Games.Select(g => Predict(g, c)).ToList();

    public static string PresetName(Preset p) => p switch
    {
        Preset.Low => "Низкие", Preset.Medium => "Средние", Preset.High => "Высокие", _ => "Ультра",
    };
}
