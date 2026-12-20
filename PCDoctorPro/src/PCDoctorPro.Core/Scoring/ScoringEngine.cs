using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Scoring;

/// <summary>
/// Transparent scoring engine. Every score carries its basis, contributions,
/// weights, missing data and warnings. Missing data is never 0 and never 100.
/// </summary>
public sealed class ScoringEngine : IScoringService
{
    public string Version => AppConstants.ScoringVersion;

    public OverallState StateForScore(double? score) => score switch
    {
        null => OverallState.InsufficientData,
        >= 90 => OverallState.Excellent,
        >= 80 => OverallState.Good,
        >= 70 => OverallState.Fair,
        >= 50 => OverallState.NeedsAttention,
        >= 25 => OverallState.Poor,
        _ => OverallState.Critical,
    };

    public PerformanceComparison ComparePerformance(double measured, ReferenceResult? reference, string unit)
    {
        if (reference is null || reference.Value <= 0 || double.IsNaN(measured) || double.IsInfinity(measured) || measured < 0)
            return new PerformanceComparison
            {
                Measured = measured, Unit = unit, HasReference = false,
                Explanation = "No comparable reference result for this exact hardware model, algorithm version and settings."
            };

        double ratio = reference.HigherIsBetter
            ? measured / reference.Value * 100.0
            : reference.Value / Math.Max(measured, double.Epsilon) * 100.0;
        if (double.IsNaN(ratio) || double.IsInfinity(ratio))
            return new PerformanceComparison { Measured = measured, Reference = reference.Value, Unit = unit, HasReference = true, Explanation = "Reference comparison is not numerically valid." };

        return new PerformanceComparison
        {
            Measured = measured, Reference = reference.Value, Unit = unit,
            HigherIsBetter = reference.HigherIsBetter, HasReference = true,
            RatioPct = ratio, Score = Math.Clamp(ratio, 0, 100),
            Explanation = reference.IsUserBaseline
                ? $"Relative to your saved baseline ({reference.Source}): {ratio:F1}%."
                : $"Relative to reference ({reference.Source}): {ratio:F1}%."
        };
    }

    public ScoreDetail ScoreCooling(CoolingTestResult result, ThermalProfile profile)
    {
        var weights = ScoreWeights.Default;
        return CoolingScorer.Score(result, profile, weights, Version);
    }

    public ScoreReport ScoreSession(DiagnosticSession session, ScoreWeights? weights = null)
    {
        weights ??= ScoreWeights.Default;
        weights.Validate();

        var criticalFlags = new List<string>();
        var perf = PerformanceScorer.Score(session, out var perfCov);
        var cool = CoolingScorer.ScoreSession(session, weights, Version, out var coolCov);
        var health = HealthScorer.Score(session, criticalFlags, out var healthCov);
        var stab = StabilityScorer.Score(session, out var stabCov);

        var parts = new Dictionary<string, (ScoreDetail? d, double w)>
        {
            ["performance"] = (perf, weights.Performance),
            ["cooling"] = (cool, weights.Cooling),
            ["health"] = (health, weights.Health),
            ["stability"] = (stab, weights.Stability),
        };
        var available = parts.Where(kv => kv.Value.d?.Value.HasValue == true)
            .ToDictionary(kv => kv.Key, kv => kv.Value.w);
        var norm = Statistics.NormalizeWeights(
            parts.ToDictionary(kv => kv.Key, kv => kv.Value.w),
            available.Keys.ToHashSet());

        double? overall = null;
        var contributions = new Dictionary<string, double>();
        var missing = new List<string>();
        if (norm.Count > 0)
        {
            double sum = 0;
            foreach (var (key, w) in norm)
            {
                var v = parts[key].d!.Value!.Value;
                sum += v * w;
                contributions[key] = v;
            }
            overall = sum;
        }
        else
        {
            missing.Add("No scorable component data available.");
        }
        foreach (var (key, (d, _)) in parts)
            if (d?.Value == null) missing.Add($"{key}: insufficient data");

        var coverage = new[] { perfCov, coolCov, healthCov, stabCov }.Average();
        // Critical issues cap the overall score so they cannot hide behind a good average.
        var warnings = new List<string>();
        if (criticalFlags.Count > 0)
        {
            warnings.Add($"Critical flags present ({criticalFlags.Count}); overall score capped at 24 (Critical).");
            if (overall.HasValue) overall = Math.Min(overall.Value, 24);
        }
        var confidence = ComputeConfidence(session, coverage, criticalFlags.Count == 0);

        var overallDetail = new ScoreDetail
        {
            Kind = ScoreKind.Overall, Value = Guard.ClampScore(overall),
            State = overall.HasValue ? StateForScore(Guard.ClampScore(overall)) : OverallState.InsufficientData,
            Confidence = confidence, Coverage = coverage,
            Basis = "Weighted mean of available component scores with normalized weights.",
            Explanation = overall.HasValue
                ? $"Overall {overall:F1}/100 from {norm.Count} of 4 categories. Coverage {coverage:P0}, confidence {confidence:P0}."
                : "Not enough data to compute an overall score.",
            Contributions = contributions, Weights = norm,
            MissingData = missing, Warnings = warnings,
            AlgorithmVersion = Version
        };

        return new ScoreReport
        {
            Performance = perf, Cooling = cool, Health = health, Stability = stab,
            Overall = overallDetail, Confidence = confidence, Coverage = coverage,
            ScoringVersion = Version, CriticalFlags = criticalFlags
        };
    }

    private static double ComputeConfidence(DiagnosticSession session, double coverage, bool noCritical)
    {
        // Confidence reflects test depth: completed tests, sensors present, no cancellation.
        var results = session.Results;
        if (results.Count == 0) return 0.1;
        var completed = results.Count(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings);
        var frac = (double)completed / results.Count;
        var sensorBonus = session.Machine.Sensors.Count > 10 ? 0.1 : 0.0;
        var conf = 0.25 + 0.5 * coverage + 0.25 * frac + sensorBonus;
        if (!noCritical) conf = Math.Min(conf, 0.6);
        return Math.Clamp(conf, 0, 1);
    }
}
