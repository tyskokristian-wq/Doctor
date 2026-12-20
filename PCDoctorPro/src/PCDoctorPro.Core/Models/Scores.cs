using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Models;

/// <summary>Single score with full explanation (never a bare number).</summary>
public sealed record ScoreDetail
{
    public ScoreKind Kind { get; init; }
    public double? Value { get; init; }
    public OverallState State { get; init; } = OverallState.NoData;
    public double Confidence { get; init; }
    public double Coverage { get; init; }
    public string Basis { get; init; } = string.Empty;
    public string Explanation { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, double> Contributions { get; init; }
        = new Dictionary<string, double>();
    public IReadOnlyDictionary<string, double> Weights { get; init; }
        = new Dictionary<string, double>();
    public IReadOnlyList<string> UsedMetrics { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> MissingData { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public string AlgorithmVersion { get; init; } = string.Empty;
    public DateTimeOffset CalculatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>All scores for a session.</summary>
public sealed record ScoreReport
{
    public ScoreDetail? Performance { get; init; }
    public ScoreDetail? Cooling { get; init; }
    public ScoreDetail? Health { get; init; }
    public ScoreDetail? Stability { get; init; }
    public ScoreDetail? Overall { get; init; }
    public double Confidence { get; init; }
    public double Coverage { get; init; }
    public string ScoringVersion { get; init; } = string.Empty;
    public DateTimeOffset CalculatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public IReadOnlyList<string> CriticalFlags { get; init; } = Array.Empty<string>();
}

/// <summary>Reference (baseline) result for performance comparison.</summary>
public sealed record ReferenceResult
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string HardwareModel { get; init; } = string.Empty;
    public string NormalizedModel { get; init; } = string.Empty;
    public ComponentType Component { get; init; }
    public TestKind TestKind { get; init; }
    public string AlgorithmVersion { get; init; } = string.Empty;
    public string SettingsHash { get; init; } = string.Empty;
    public string SettingsSummary { get; init; } = string.Empty;
    public double Value { get; init; }
    public string Unit { get; init; } = string.Empty;
    public bool HigherIsBetter { get; init; } = true;
    public string Source { get; init; } = string.Empty;
    public int? SampleSize { get; init; }
    public DateTimeOffset? CollectedAtUtc { get; init; }
    public bool IsUserBaseline { get; init; }
}

/// <summary>Performance vs reference comparison.</summary>
public sealed record PerformanceComparison
{
    public double Measured { get; init; }
    public double? Reference { get; init; }
    public double? RatioPct { get; init; }
    public double? Score { get; init; }
    public string Unit { get; init; } = string.Empty;
    public bool HigherIsBetter { get; init; } = true;
    public bool HasReference { get; init; }
    public string Explanation { get; init; } = string.Empty;
}
