using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Scoring;

internal static class CoolingScorer
{
    public static ScoreDetail Score(CoolingTestResult result, ThermalProfile profile, ScoreWeights w, string version)
    {
        var contributions = new Dictionary<string, double>();
        var usedWeights = new Dictionary<string, double>();
        var missing = new List<string>();
        var warnings = new List<string>();
        var used = new List<string>();

        // 1) Headroom (35%)
        double? headroomScore = null;
        var limit = result.ThermalLimitC ?? profile.AssumedLimitC;
        var limitSource = result.ThermalLimitC.HasValue ? result.LimitSource : ThermalLimitSource.ConservativeFallback;
        if (result.MaxTempC.HasValue)
        {
            var headroom = limit - result.MaxTempC.Value;
            headroomScore = HeadroomToScore(headroom);
            contributions["headroom"] = headroomScore.Value;
            usedWeights["headroom"] = w.CoolingHeadroom;
            used.Add($"Max {result.MaxTempC:F1}C vs limit {limit:F0}C (headroom {headroom:F1}C, source {limitSource}).");
            if (limitSource == ThermalLimitSource.ConservativeFallback)
                warnings.Add("Thermal limit is a conservative fallback, not a vendor-confirmed value.");
        }
        else missing.Add("Maximum temperature under load is unknown.");

        // 2) No throttling (25%)
        double? throttleScore = null;
        if (result.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings)
        {
            throttleScore = result.ThrottlingDetected ? 15 : 100;
            if (result.ThrottleEvidence != ThrottleEvidence.None && !result.ThrottlingDetected)
            {
                throttleScore = 70;
                warnings.Add($"Partial throttling evidence: {result.ThrottleEvidence}.");
            }
            contributions["no_throttle"] = throttleScore.Value;
            usedWeights["no_throttle"] = w.CoolingNoThrottle;
            used.Add($"Throttling detected: {result.ThrottlingDetected} ({result.ThrottleEvidence}).");
        }
        else missing.Add("Throttling analysis requires a completed cooling test.");

        // 3) Stability (20%)
        double? stabScore = null;
        if (result.PerformanceLossPct.HasValue)
        {
            var loss = result.PerformanceLossPct.Value;
            stabScore = loss <= 2 ? 100 : loss >= 30 ? 0 : 100 - (loss - 2) * (100.0 / 28.0);
            contributions["stability"] = stabScore.Value;
            usedWeights["stability"] = w.CoolingStability;
            used.Add($"Performance loss under heat: {loss:F1}%.");
        }
        else missing.Add("Performance loss under sustained load is unknown.");

        // 4) Recovery (10%)
        double? recScore = null;
        if (result.RecoveryTimeS.HasValue)
        {
            var t = result.RecoveryTimeS.Value;
            recScore = t <= 60 ? 100 : t >= 600 ? 20 : 100 - (t - 60) * (80.0 / 540.0);
            contributions["recovery"] = recScore.Value;
            usedWeights["recovery"] = w.CoolingRecovery;
            used.Add($"Recovery time: {t:F0}s.");
        }
        else missing.Add("Post-load recovery time was not measured.");

        // 5) Fan response (10%)
        double? fanScore = result.FanResponseScore;
        if (fanScore.HasValue)
        {
            contributions["fan_response"] = fanScore.Value;
            usedWeights["fan_response"] = w.CoolingFanResponse;
            used.Add($"Fan response score: {fanScore:F0}.");
        }
        else missing.Add("Fan response could not be evaluated (no controllable fan sensor or Fan Stop mode).");

        var norm = Statistics.NormalizeWeights(usedWeights, usedWeights.Keys.ToHashSet());
        double? value = norm.Count > 0 ? norm.Sum(kv => contributions[kv.Key] * kv.Value) : null;
        var coverage = norm.Count / 5.0;
        var engine = new ScoringEngine();
        return new ScoreDetail
        {
            Kind = ScoreKind.Cooling, Value = Guard.ClampScore(value),
            State = value.HasValue ? engine.StateForScore(value) : OverallState.InsufficientData,
            Confidence = 0.25 + 0.55 * coverage, Coverage = coverage,
            Basis = "Headroom 35 / no-throttle 25 / stability 20 / recovery 10 / fan response 10 with normalized weights.",
            Explanation = value.HasValue
                ? $"Cooling {value:F1}/100 for {result.ComponentName}. Coverage {coverage:P0}."
                : $"Cooling of {result.ComponentName} cannot be scored: critical data missing.",
            Contributions = contributions, Weights = norm,
            UsedMetrics = used, MissingData = missing, Warnings = warnings,
            AlgorithmVersion = version
        };
    }

    public static ScoreDetail? ScoreSession(DiagnosticSession session, ScoreWeights w, string version, out double coverage)
    {
        var cooling = session.Results.OfType<CoolingTestResult>()
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings).ToList();
        var profile = ThermalProfiles.For(ThermalProfileKind.DesktopCpu);
        if (cooling.Count == 0)
        {
            // Fallback: score from live/idle temps if at least some sensor data exists.
            var temps = session.Machine.Sensors
                .Where(s => s.Kind == SensorKind.Temperature && s.Value.HasValue).ToList();
            coverage = 0;
            if (temps.Count == 0)
                return new ScoreDetail
                {
                    Kind = ScoreKind.Cooling, Value = null, State = OverallState.InsufficientData,
                    Confidence = 0, Coverage = 0,
                    Basis = "No cooling test and no temperature sensors.",
                    Explanation = "Cooling score requires a cooling check or temperature sensors.",
                    MissingData = new[] { "Cooling test was not performed.", "No temperature sensors available." },
                    AlgorithmVersion = version
                };
            // Idle-only heuristic: explicitly marked as preliminary with low confidence.
            var worst = temps.Max(t => t.Value!.Value);
            var idleScore = worst <= 50 ? 80 : worst <= 65 ? 65 : worst <= 80 ? 45 : 25;
            coverage = 0.2;
            return new ScoreDetail
            {
                Kind = ScoreKind.Cooling, Value = idleScore,
                State = new ScoringEngine().StateForScore(idleScore),
                Confidence = 0.25, Coverage = coverage,
                Basis = "Preliminary idle-temperature heuristic only (no load test).",
                Explanation = $"Preliminary cooling {idleScore}/100 from idle temperatures (worst {worst:F1}C). Run a cooling check for a reliable score.",
                Contributions = new Dictionary<string, double> { ["idle_heuristic"] = idleScore },
                Weights = new Dictionary<string, double> { ["idle_heuristic"] = 1.0 },
                UsedMetrics = new[] { $"Idle sensors: {temps.Count}" },
                MissingData = new[] { "Cooling check under load was not performed." },
                Warnings = new[] { "Idle-only estimate; not a physical cooling efficiency measurement." },
                AlgorithmVersion = version
            };
        }

        var details = cooling.Select(c =>
        {
            var p = c.Component switch
            {
                ComponentType.Cpu => ThermalProfiles.For(session.Machine.Cpu.IsMobile ? ThermalProfileKind.MobileCpu : ThermalProfileKind.DesktopCpu),
                ComponentType.Gpu => ThermalProfiles.For(ThermalProfileKind.DesktopGpu),
                ComponentType.Storage => ThermalProfiles.For(ThermalProfileKind.NvmeSsd),
                _ => profile
            };
            return Score(c, p, w, version);
        }).ToList();
        var scored = details.Where(d => d.Value.HasValue).ToList();
        coverage = scored.Count == 0 ? 0 : details.Average(d => d.Coverage);
        if (scored.Count == 0)
            return new ScoreDetail
            {
                Kind = ScoreKind.Cooling, Value = null, State = OverallState.InsufficientData,
                Confidence = 0, Coverage = coverage,
                Basis = "Cooling tests completed but critical data is missing.",
                Explanation = "Cooling tests did not produce enough data for scoring.",
                MissingData = details.SelectMany(d => d.MissingData).Distinct().ToList(),
                AlgorithmVersion = version
            };
        var value = scored.Average(d => d.Value!.Value);
        return new ScoreDetail
        {
            Kind = ScoreKind.Cooling, Value = value,
            State = new ScoringEngine().StateForScore(value),
            Confidence = 0.3 + 0.5 * coverage, Coverage = coverage,
            Basis = $"Mean of {scored.Count} component cooling scores.",
            Explanation = $"Cooling {value:F1}/100 from {scored.Count} component(s).",
            Contributions = scored.ToDictionary(d => d.Explanation, d => d.Value!.Value),
            Weights = scored.ToDictionary(d => d.Explanation, _ => 1.0 / scored.Count),
            UsedMetrics = details.SelectMany(d => d.UsedMetrics).ToList(),
            MissingData = details.SelectMany(d => d.MissingData).Distinct().ToList(),
            Warnings = details.SelectMany(d => d.Warnings).Distinct().ToList(),
            AlgorithmVersion = version
        };
    }

    private static double HeadroomToScore(double headroomC)
    {
        if (headroomC >= 30) return 100;
        if (headroomC >= 20) return 90;
        if (headroomC >= 15) return 80;
        if (headroomC >= 10) return 65;
        if (headroomC >= 5) return 45;
        if (headroomC >= 0) return 25;
        return 5;
    }
}
