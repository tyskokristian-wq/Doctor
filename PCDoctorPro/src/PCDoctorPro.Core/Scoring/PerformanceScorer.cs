using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Scoring;

internal static class PerformanceScorer
{
    public static ScoreDetail? Score(DiagnosticSession session, out double coverage)
    {
        var used = new List<string>();
        var missing = new List<string>();
        var warnings = new List<string>();
        var parts = new List<(string name, double value, double weight)>();

        var cpu = session.Results.OfType<CpuTestResult>()
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings).ToList();
        var gpu = session.Results.OfType<GpuTestResult>()
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings).ToList();
        var mem = session.Results.OfType<MemoryTestResult>()
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings).ToList();
        var stor = session.Results.OfType<StorageTestResult>()
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings).ToList();

        if (cpu.Count > 0)
        {
            // Without a reference DB entry we score internal consistency + stability,
            // and clearly state that no external comparison was possible.
            var stabilities = cpu.Where(c => c.StabilityPct.HasValue).Select(c => c.StabilityPct!.Value).ToList();
            var integrityOk = cpu.All(c => c.ChecksumMismatches == 0);
            double cpuScore = stabilities.Count > 0 ? stabilities.Average() : 75;
            if (!integrityOk) { cpuScore = Math.Min(cpuScore, 20); warnings.Add("CPU computation integrity errors detected."); }
            var loss = cpu.Where(c => c.WarmupLossPct.HasValue).Select(c => c.WarmupLossPct!.Value).ToList();
            if (loss.Count > 0 && loss.Average() > 10)
            {
                cpuScore -= Math.Min(25, (loss.Average() - 10) * 0.8);
                warnings.Add($"CPU performance dropped {loss.Average():F1}% after warm-up.");
            }
            parts.Add(("cpu", Math.Clamp(cpuScore, 0, 100), 0.35));
            used.Add($"CPU tests: {cpu.Count}");
        }
        else missing.Add("CPU performance tests were not completed.");

        if (gpu.Count > 0)
        {
            var real = gpu.Where(g => !g.IsSoftwareRendering).ToList();
            if (real.Count == 0)
            {
                missing.Add("Only software-rendered GPU results exist; physical GPU was not measured.");
                warnings.Add("Software adapter results are excluded from the GPU score.");
            }
            else
            {
                var st = real.Where(g => g.FrameStabilityPct.HasValue).Select(g => g.FrameStabilityPct!.Value).ToList();
                double g = st.Count > 0 ? 0.4 * 75 + 0.6 * st.Average() : 70;
                var loss = real.Where(x => x.WarmupLossPct.HasValue).Select(x => x.WarmupLossPct!.Value).ToList();
                if (loss.Count > 0 && loss.Average() > 12) { g -= Math.Min(25, (loss.Average() - 12) * 0.8); warnings.Add($"GPU performance dropped {loss.Average():F1}% after warm-up."); }
                parts.Add(("gpu", Math.Clamp(g, 0, 100), 0.35));
                used.Add($"GPU tests: {real.Count}");
            }
        }
        else missing.Add("GPU performance tests were not completed.");

        if (mem.Count > 0)
        {
            var err = mem.Sum(m => m.Errors);
            double m = err == 0 ? 90 : 10;
            if (err > 0) warnings.Add($"Memory integrity errors: {err}.");
            parts.Add(("memory", m, 0.15));
            used.Add($"Memory tests: {mem.Count}");
        }
        else missing.Add("Memory tests were not completed.");

        if (stor.Count > 0)
        {
            double s = stor.All(x => x.Status == TestStatus.Completed) ? 85 : 70;
            parts.Add(("storage", s, 0.15));
            used.Add($"Storage tests: {stor.Count}");
        }
        else missing.Add("Storage tests were not completed.");

        coverage = parts.Count / 4.0;
        if (parts.Count == 0)
            return new ScoreDetail
            {
                Kind = ScoreKind.Performance, Value = null, State = OverallState.InsufficientData,
                Confidence = 0, Coverage = 0,
                Basis = "No completed performance tests.",
                Explanation = "Performance score requires at least one completed CPU, GPU, memory or storage test.",
                MissingData = missing, AlgorithmVersion = AppConstants.ScoringVersion
            };

        var wSum = parts.Sum(p => p.weight);
        var value = parts.Sum(p => p.value * p.weight / wSum);
        return new ScoreDetail
        {
            Kind = ScoreKind.Performance, Value = Math.Clamp(value, 0, 100),
            State = new ScoringEngine().StateForScore(value),
            Confidence = 0.3 + 0.5 * coverage, Coverage = coverage,
            Basis = "Weighted mean of completed component performance checks (internal consistency; reference comparison shown separately per test).",
            Explanation = $"Performance {value:F1}/100 from {parts.Count} of 4 component groups.",
            Contributions = parts.ToDictionary(p => p.name, p => p.value),
            Weights = parts.ToDictionary(p => p.name, p => p.weight / wSum),
            UsedMetrics = used, MissingData = missing, Warnings = warnings,
            AlgorithmVersion = AppConstants.ScoringVersion
        };
    }
}
