using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Scoring;

internal static class HealthScorer
{
    public static ScoreDetail? Score(DiagnosticSession session, List<string> criticalFlags, out double coverage)
    {
        var warnings = new List<string>();
        var missing = new List<string>();
        var used = new List<string>();
        var parts = new List<(string name, double value, double weight)>();

        // Storage health (50% of health)
        var drives = session.Machine.Storage;
        if (drives.Count == 0)
        {
            missing.Add("No storage devices detected.");
        }
        else
        {
            var driveScores = new List<double>();
            foreach (var d in drives)
            {
                var (score, flags) = ScoreDrive(d);
                driveScores.Add(score);
                criticalFlags.AddRange(flags.Select(f => $"{d.Model}: {f}"));
                if (flags.Count > 0) warnings.Add($"{d.Model}: {string.Join("; ", flags)}");
            }
            parts.Add(("storage", driveScores.Average(), 0.5));
            used.Add($"Storage devices: {drives.Count}");
        }

        // Memory integrity (25%)
        var memResults = session.Results.OfType<MemoryTestResult>()
            .Where(r => r.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings).ToList();
        if (memResults.Count == 0)
        {
            missing.Add("Memory integrity was not tested (tested region only, never the whole RAM).");
        }
        else
        {
            var errors = memResults.Sum(m => m.Errors);
            if (errors > 0)
            {
                criticalFlags.Add($"Memory integrity errors: {errors}");
                warnings.Add($"Memory errors detected: {errors}. The tested region is faulty; run Windows Memory Diagnostic for full coverage.");
                parts.Add(("memory", 5, 0.25));
            }
            else parts.Add(("memory", 95, 0.25));
            used.Add($"Memory tests: {memResults.Count}");
        }

        // Battery wear (15%, laptops only)
        var battery = session.Machine.Battery;
        if (battery is { Present: true } && battery.WearPercent.HasValue)
        {
            var wear = battery.WearPercent.Value;
            var bScore = wear <= 10 ? 95 : wear <= 20 ? 80 : wear <= 35 ? 60 : wear <= 50 ? 40 : 20;
            parts.Add(("battery", bScore, 0.15));
            used.Add($"Battery wear: {wear:F1}%");
            if (wear > 35) warnings.Add($"Battery wear is {wear:F1}%.");
        }
        else if (session.Machine.System.IsLaptop)
        {
            missing.Add("Battery wear is unknown.");
        }

        // Free space (10%)
        var lowSpace = drives.Where(d => d.SizeBytes > 0 && (double)d.FreeBytes / d.SizeBytes < 0.1).ToList();
        if (drives.Count > 0)
        {
            if (lowSpace.Count > 0)
            {
                warnings.Add($"Low free space on: {string.Join(", ", lowSpace.Select(d => d.Model))}.");
                parts.Add(("capacity", 55, 0.1));
            }
            else parts.Add(("capacity", 95, 0.1));
            used.Add("Disk free space evaluated.");
        }

        coverage = parts.Count / 4.0;
        if (parts.Count == 0)
            return new ScoreDetail
            {
                Kind = ScoreKind.Health, Value = null, State = OverallState.InsufficientData,
                Confidence = 0, Coverage = 0,
                Basis = "No health signals available.",
                Explanation = "Health score requires storage, memory or battery data.",
                MissingData = missing, AlgorithmVersion = AppConstants.ScoringVersion
            };

        var wSum = parts.Sum(p => p.weight);
        var value = parts.Sum(p => p.value * p.weight / wSum);
        return new ScoreDetail
        {
            Kind = ScoreKind.Health, Value = Math.Clamp(value, 0, 100),
            State = new ScoringEngine().StateForScore(value),
            Confidence = 0.3 + 0.5 * coverage, Coverage = coverage,
            Basis = "Storage 50 / memory 25 / battery 15 / free space 10 with normalized weights.",
            Explanation = $"Health {value:F1}/100 from {parts.Count} signal group(s).",
            Contributions = parts.ToDictionary(p => p.name, p => p.value),
            Weights = parts.ToDictionary(p => p.name, p => p.weight / wSum),
            UsedMetrics = used, MissingData = missing, Warnings = warnings,
            AlgorithmVersion = AppConstants.ScoringVersion
        };
    }

    private static (double score, List<string> flags) ScoreDrive(StorageInfo d)
    {
        var flags = new List<string>();
        double score = 90; // start optimistic, subtract on evidence; absence of SMART is NOT 100
        var hasSignals = false;

        if (d.CriticalWarnings.Count > 0)
        {
            flags.AddRange(d.CriticalWarnings.Select(w => $"critical warning: {w}"));
            score = Math.Min(score, 10);
            hasSignals = true;
        }
        if (d.SmartOk == false)
        {
            flags.Add("SMART predicts failure");
            score = Math.Min(score, 10);
            hasSignals = true;
        }
        if (d.ReallocatedSectors.GetValueOrDefault() > 0)
        {
            score -= Math.Min(40, 10 + d.ReallocatedSectors!.Value / 10.0);
            flags.Add($"reallocated sectors: {d.ReallocatedSectors}");
            hasSignals = true;
        }
        if (d.PendingSectors.GetValueOrDefault() > 0)
        {
            score -= Math.Min(30, 10 + d.PendingSectors!.Value / 5.0);
            flags.Add($"pending sectors: {d.PendingSectors}");
            hasSignals = true;
        }
        if (d.UncorrectableErrors.GetValueOrDefault() > 0)
        {
            score -= Math.Min(40, 15 + d.UncorrectableErrors!.Value);
            flags.Add($"uncorrectable errors: {d.UncorrectableErrors}");
            hasSignals = true;
        }
        if (d.PercentageUsed.HasValue)
        {
            hasSignals = true;
            var used = d.PercentageUsed.Value;
            if (used >= 100) { score = Math.Min(score, 15); flags.Add($"SSD resource exhausted ({used:F0}% used)"); }
            else if (used >= 90) score -= 30;
            else if (used >= 70) score -= 15;
            else if (used >= 50) score -= 5;
        }
        if (!hasSignals)
        {
            // No SMART at all: cap the score, never claim perfect health.
            score = Math.Min(score, 70);
        }
        return (Math.Clamp(score, 0, 100), flags);
    }
}
