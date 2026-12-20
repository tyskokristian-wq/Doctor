using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Helpers;

public static class Statistics
{
    public static MeasurementStatistics Describe(IReadOnlyList<double> values, string unit)
    {
        if (values.Count == 0)
            return new MeasurementStatistics { Samples = 0, Unit = unit };
        var sorted = values.OrderBy(v => v).ToArray();
        var mean = values.Average();
        var median = sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2.0;
        var variance = values.Count > 1
            ? values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1)
            : 0;
        var stdDev = Math.Sqrt(Math.Max(0, variance));
        var cv = Math.Abs(mean) > double.Epsilon ? stdDev / Math.Abs(mean) * 100.0 : 0;
        return new MeasurementStatistics
        {
            Samples = values.Count, Mean = mean, Median = median,
            Min = sorted[0], Max = sorted[^1], StdDev = stdDev,
            CoefficientOfVariationPct = cv, Unit = unit
        };
    }

    public static double Percentile(IReadOnlyList<double> values, double percentile01)
    {
        if (values.Count == 0) return double.NaN;
        var p = Math.Clamp(percentile01, 0, 1);
        var sorted = values.OrderBy(v => v).ToArray();
        var rank = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    /// <summary>Stability 0..100 from coefficient of variation (lower CV = higher stability).</summary>
    public static double StabilityFromCv(double cvPct)
    {
        if (double.IsNaN(cvPct) || double.IsInfinity(cvPct)) return 0;
        if (cvPct <= 1) return 100;
        if (cvPct >= 25) return 0;
        return Math.Clamp(100 - (cvPct - 1) * (100.0 / 24.0), 0, 100);
    }

    /// <summary>Normalizes weights of available components to sum 1.0.</summary>
    public static IReadOnlyDictionary<string, double> NormalizeWeights(
        IReadOnlyDictionary<string, double> weights, IReadOnlySet<string> available)
    {
        var kept = weights.Where(kv => available.Contains(kv.Key) && kv.Value > 0).ToList();
        var sum = kept.Sum(kv => kv.Value);
        if (sum <= 0 || kept.Count == 0)
            return new Dictionary<string, double>();
        return kept.ToDictionary(kv => kv.Key, kv => kv.Value / sum);
    }
}
