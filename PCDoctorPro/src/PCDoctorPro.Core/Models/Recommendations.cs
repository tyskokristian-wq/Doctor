using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Models;

public sealed record Recommendation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public Severity Severity { get; init; } = Severity.Info;
    public ComponentType Component { get; init; } = ComponentType.Unknown;
    public string ObservedValue { get; init; } = string.Empty;
    public string? ExpectedRange { get; init; }
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<string> PossibleCauses { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Consequences { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Actions { get; init; } = Array.Empty<string>();
    public double Confidence { get; init; }
    public string Basis { get; init; } = string.Empty;
    public string RuleId { get; init; } = string.Empty;
}

public sealed record AppAlert
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public Severity Severity { get; init; } = Severity.Info;
    public ComponentType Component { get; init; } = ComponentType.Unknown;
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? SensorId { get; init; }
    public bool Acknowledged { get; init; }
}
