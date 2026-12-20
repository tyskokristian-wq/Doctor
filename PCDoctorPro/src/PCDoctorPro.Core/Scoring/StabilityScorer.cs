using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Scoring;

internal static class StabilityScorer
{
    public static ScoreDetail? Score(DiagnosticSession session, out double coverage)
    {
        var results = session.Results
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings
                or TestStatus.Failed or TestStatus.SafetyStopped).ToList();
        var missing = new List<string>();
        var warnings = new List<string>();
        var used = new List<string>();

        if (results.Count == 0)
        {
            coverage = 0;
            missing.Add("No stability-relevant tests were executed.");
            return new ScoreDetail
            {
                Kind = ScoreKind.Stability, Value = null, State = OverallState.NotTested,
                Confidence = 0, Coverage = 0,
                Basis = "No executed tests.",
                Explanation = "Stability score requires executed tests. Status: not tested.",
                MissingData = missing, AlgorithmVersion = AppConstants.ScoringVersion
            };
        }

        var failed = results.Count(r => r.Status is TestStatus.Failed or TestStatus.SafetyStopped);
        var cancelled = session.Results.Count(r => r.Status == TestStatus.Cancelled);
        var cvScores = new List<double>();
        foreach (var r in results)
        {
            if (r.Timeline.Count >= 5 && r.Timeline.Any(s => s.Score.HasValue))
            {
                var vals = r.Timeline.Where(s => s.Score.HasValue).Select(s => s.Score!.Value).ToList();
                var stats = Statistics.Describe(vals, "");
                cvScores.Add(Statistics.StabilityFromCv(stats.CoefficientOfVariationPct));
            }
        }
        if (results.Any(r => r.ThrottlingDetected))
            warnings.Add("Throttling was detected during at least one test.");
        if (cancelled > 0)
            warnings.Add($"{cancelled} test(s) were cancelled; stability evidence is incomplete.");

        double completion = results.Count > 0 ? (double)(results.Count - failed) / results.Count : 0;
        double cvPart = cvScores.Count > 0 ? cvScores.Average() : 70;
        double value = 100 * (0.45 * completion + 0.35 * (cvPart / 100.0) + 0.20 * (failed == 0 ? 1 : 0));
        if (failed > 0) value = Math.Min(value, 40);

        used.Add($"Evaluated tests: {results.Count}, failed/safety-stopped: {failed}.");
        if (cvScores.Count > 0) used.Add($"Timeline stability series: {cvScores.Count}.");
        else missing.Add("Per-sample timelines are missing; stability is estimated from completion only.");

        coverage = Math.Clamp(0.3 + 0.7 * (results.Count / 6.0), 0, 1);
        return new ScoreDetail
        {
            Kind = ScoreKind.Stability, Value = Math.Clamp(value, 0, 100),
            State = new ScoringEngine().StateForScore(value),
            Confidence = 0.3 + 0.5 * coverage, Coverage = coverage,
            Basis = "Completion 45 / timeline consistency 35 / zero-failure bonus 20.",
            Explanation = $"Stability {value:F1}/100 from {results.Count} test(s).",
            Contributions = new Dictionary<string, double>
            {
                ["completion"] = completion * 100, ["consistency"] = cvPart,
                ["zero_failures"] = failed == 0 ? 100 : 0
            },
            Weights = new Dictionary<string, double> { ["completion"] = 0.45, ["consistency"] = 0.35, ["zero_failures"] = 0.20 },
            UsedMetrics = used, MissingData = missing, Warnings = warnings,
            AlgorithmVersion = AppConstants.ScoringVersion
        };
    }
}
