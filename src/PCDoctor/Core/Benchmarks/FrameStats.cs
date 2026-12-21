using PCDoctor.Core.Models;

namespace PCDoctor.Core.Benchmarks;

public static class FrameStats
{
    /// <summary>Считает FPS-метрики по списку времён кадров (мс).</summary>
    public static SceneResult Compute(string id, string name, IReadOnlyList<double> frameTimesMs)
    {
        var r = new SceneResult { Id = id, Name = name };
        var ft = frameTimesMs.Where(t => t > 0 && t < 5000).ToArray();
        if (ft.Length == 0) return r;

        double total = ft.Sum();
        r.Frames = ft.Length;
        r.DurationSec = Math.Round(total / 1000.0, 2);
        r.AvgFps = Math.Round(ft.Length / (total / 1000.0), 1);
        r.AvgFrameTimeMs = Math.Round(total / ft.Length, 2);

        var sorted = ft.OrderByDescending(t => t).ToArray(); // худшие кадры впереди
        r.Low1Fps = Math.Round(1000.0 / AvgOfTop(sorted, 0.01), 1);
        r.Low01Fps = Math.Round(1000.0 / AvgOfTop(sorted, 0.001), 1);
        r.MinFps = Math.Round(1000.0 / sorted[0], 1);
        r.MaxFps = Math.Round(1000.0 / sorted[^1], 1);
        r.P99FrameTimeMs = Math.Round(sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(sorted.Length * 0.01))], 2);
        double mean = total / ft.Length;
        r.FrameTimeStdDevMs = Math.Round(Math.Sqrt(ft.Sum(t => (t - mean) * (t - mean)) / ft.Length), 2);

        // Прореживание до ~600 точек: в каждой корзине берём максимум, чтобы не терять фризы
        const int points = 600;
        int bucket = Math.Max(1, ft.Length / points);
        for (int i = 0; i < ft.Length; i += bucket)
        {
            double max = 0;
            for (int j = i; j < Math.Min(ft.Length, i + bucket); j++) max = Math.Max(max, ft[j]);
            r.FrameTimeGraph.Add(Math.Round(max, 2));
        }
        return r;
    }

    private static double AvgOfTop(double[] sortedDesc, double fraction)
    {
        int n = Math.Max(1, (int)Math.Ceiling(sortedDesc.Length * fraction));
        double sum = 0;
        for (int i = 0; i < n; i++) sum += sortedDesc[i];
        return sum / n;
    }
}
