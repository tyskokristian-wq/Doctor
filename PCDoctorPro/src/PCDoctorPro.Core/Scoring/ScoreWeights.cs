namespace PCDoctorPro.Core.Scoring;

/// <summary>Configurable scoring weights. All weights must be non-negative; they are normalized.</summary>
public sealed record ScoreWeights
{
    public static string Version => "weights.v1";

    // Overall = Performance*Pw + Cooling*Cw + Health*Hw + Stability*Sw
    public double Performance { get; init; } = 0.30;
    public double Cooling { get; init; } = 0.30;
    public double Health { get; init; } = 0.25;
    public double Stability { get; init; } = 0.15;

    // Cooling sub-weights
    public double CoolingHeadroom { get; init; } = 0.35;
    public double CoolingNoThrottle { get; init; } = 0.25;
    public double CoolingStability { get; init; } = 0.20;
    public double CoolingRecovery { get; init; } = 0.10;
    public double CoolingFanResponse { get; init; } = 0.10;

    public static ScoreWeights Default { get; } = new();

    public void Validate()
    {
        foreach (var (name, v) in Enumerate())
        {
            if (double.IsNaN(v) || double.IsInfinity(v) || v < 0)
                throw new ArgumentException($"Invalid weight {name}={v}.");
        }
    }

    private IEnumerable<(string, double)> Enumerate()
    {
        yield return (nameof(Performance), Performance);
        yield return (nameof(Cooling), Cooling);
        yield return (nameof(Health), Health);
        yield return (nameof(Stability), Stability);
        yield return (nameof(CoolingHeadroom), CoolingHeadroom);
        yield return (nameof(CoolingNoThrottle), CoolingNoThrottle);
        yield return (nameof(CoolingStability), CoolingStability);
        yield return (nameof(CoolingRecovery), CoolingRecovery);
        yield return (nameof(CoolingFanResponse), CoolingFanResponse);
    }
}
