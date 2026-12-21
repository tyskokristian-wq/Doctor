using PCDoctor.Core.Models;

namespace PCDoctor.Core.Analysis;

public sealed class ComparisonRow
{
    public string Group { get; init; } = "";
    public string Metric { get; init; } = "";
    public double? Before { get; init; }
    public double? After { get; init; }
    public string Unit { get; init; } = "";
    public bool HigherIsBetter { get; init; } = true;
    public string Format { get; init; } = "0";

    public string BeforeText => Before.HasValue ? Before.Value.ToString(Format) + Unit : "—";
    public string AfterText => After.HasValue ? After.Value.ToString(Format) + Unit : "—";

    /// <summary>Изменение в %, со знаком «лучше = положительно».</summary>
    public double DeltaGood
    {
        get
        {
            if (Before is not > 0 || After == null) return double.NaN;
            double pct = (After.Value - Before.Value) / Before.Value * 100;
            return HigherIsBetter ? pct : -pct;
        }
    }

    public string DeltaText
    {
        get
        {
            if (Before == null || After == null) return "";
            double diff = After.Value - Before.Value;
            if (Unit.Contains('°')) return $"{(diff >= 0 ? "+" : "")}{diff:0.#} °C";
            if (Before is not > 0) return "";
            double pct = diff / Before.Value * 100;
            return $"{(pct >= 0 ? "+" : "")}{pct:0.#}%";
        }
    }
}

public static class Comparison
{
    public static List<ComparisonRow> Build(GamingTestResult? before, GamingTestResult? after)
    {
        var rows = new List<ComparisonRow>();
        if (before == null && after == null) return rows;

        rows.Add(new ComparisonRow { Group = "FPS", Metric = "Средний FPS (все сцены)", Before = before?.Bench.AvgFps, After = after?.Bench.AvgFps, Format = "0.0" });
        rows.Add(new ComparisonRow { Group = "FPS", Metric = "1% low FPS (плавность)", Before = before?.Bench.AvgLow1, After = after?.Bench.AvgLow1, Format = "0.0" });
        rows.Add(new ComparisonRow { Group = "FPS", Metric = "Итоговые очки", Before = before?.Bench.Score, After = after?.Bench.Score });

        var sceneIds = (before?.Bench.Scenes ?? new()).Select(s => s.Id)
            .Union((after?.Bench.Scenes ?? new()).Select(s => s.Id)).ToList();
        foreach (var id in sceneIds)
        {
            var b = before?.Bench.Scenes.FirstOrDefault(s => s.Id == id);
            var a = after?.Bench.Scenes.FirstOrDefault(s => s.Id == id);
            string name = (b ?? a)!.Name;
            rows.Add(new ComparisonRow { Group = name, Metric = $"{name}: средний FPS", Before = b?.AvgFps, After = a?.AvgFps, Format = "0.0" });
            rows.Add(new ComparisonRow { Group = name, Metric = $"{name}: 1% low", Before = b?.Low1Fps, After = a?.Low1Fps, Format = "0.0" });
            rows.Add(new ComparisonRow { Group = name, Metric = $"{name}: 0.1% low", Before = b?.Low01Fps, After = a?.Low01Fps, Format = "0.0" });
            rows.Add(new ComparisonRow { Group = name, Metric = $"{name}: стабильность кадра (σ)", Before = b?.FrameTimeStdDevMs, After = a?.FrameTimeStdDevMs, Unit = " мс", HigherIsBetter = false, Format = "0.00" });
        }

        var tb = before?.Thermals;
        var ta = after?.Thermals;
        rows.Add(new ComparisonRow { Group = "Температуры", Metric = "CPU: максимум", Before = tb?.CpuTempMax, After = ta?.CpuTempMax, Unit = " °C", HigherIsBetter = false });
        rows.Add(new ComparisonRow { Group = "Температуры", Metric = "CPU: средняя", Before = tb?.CpuTempAvg, After = ta?.CpuTempAvg, Unit = " °C", HigherIsBetter = false });
        rows.Add(new ComparisonRow { Group = "Температуры", Metric = "GPU: максимум", Before = tb?.GpuTempMax, After = ta?.GpuTempMax, Unit = " °C", HigherIsBetter = false });
        rows.Add(new ComparisonRow { Group = "Температуры", Metric = "GPU: средняя", Before = tb?.GpuTempAvg, After = ta?.GpuTempAvg, Unit = " °C", HigherIsBetter = false });
        rows.Add(new ComparisonRow { Group = "Частоты", Metric = "CPU: средняя частота", Before = tb?.CpuClockAvg, After = ta?.CpuClockAvg, Unit = " МГц" });
        rows.Add(new ComparisonRow { Group = "Частоты", Metric = "GPU: средняя частота", Before = tb?.GpuClockAvg, After = ta?.GpuClockAvg, Unit = " МГц" });
        rows.Add(new ComparisonRow { Group = "Частоты", Metric = "GPU: средняя загрузка", Before = tb?.GpuLoadAvg, After = ta?.GpuLoadAvg, Unit = "%" });
        return rows.Where(r => r.Before.HasValue || r.After.HasValue).ToList();
    }

    public static string Verdict(GamingTestResult? before, GamingTestResult? after)
    {
        if (before == null || after == null) return "";
        double fps = (after.Bench.AvgFps - before.Bench.AvgFps) / Math.Max(1, before.Bench.AvgFps) * 100;
        double low = (after.Bench.AvgLow1 - before.Bench.AvgLow1) / Math.Max(1, before.Bench.AvgLow1) * 100;
        string main = fps switch
        {
            >= 5 => $"Прирост среднего FPS: +{fps:0.#}%.",
            >= 1.5 => $"Небольшой прирост среднего FPS: +{fps:0.#}%.",
            > -1.5 => $"Средний FPS практически не изменился ({fps:+0.#;-0.#;0}%) — в пределах погрешности.",
            _ => $"Средний FPS снизился на {-fps:0.#}% — возможно, видеокарта прогрелась сильнее, чем в первом тесте. Повторите тест.",
        };
        string lows = low >= 3 ? $" Плавность (1% low) улучшилась на {low:0.#}% — меньше микрофризов." :
                      low <= -3 ? $" 1% low снизился на {-low:0.#}%." : "";
        return main + lows;
    }
}
