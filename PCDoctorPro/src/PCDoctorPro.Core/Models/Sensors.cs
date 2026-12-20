using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Models;

/// <summary>Static descriptor of one sensor.</summary>
public sealed record SensorDescriptor
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public ComponentType Component { get; init; } = ComponentType.Unknown;
    public string ComponentName { get; init; } = string.Empty;
    public int ComponentIndex { get; init; }
    public SensorKind Kind { get; init; } = SensorKind.Unknown;
    public string Unit { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public double? MinPlausible { get; init; }
    public double? MaxPlausible { get; init; }
}

/// <summary>Single sensor measurement with rolling statistics.</summary>
public sealed class SensorReading
{
    public SensorDescriptor Descriptor { get; }
    public double? Value { get; private set; }
    public double? Min { get; private set; }
    public double? Max { get; private set; }
    public double? Average { get; private set; }
    public long Samples { get; private set; }
    public DateTimeOffset LastUpdateUtc { get; private set; } = DateTimeOffset.MinValue;
    public DataAvailability Availability { get; private set; } = DataAvailability.Unknown;
    public SensorStatus Status { get; set; } = SensorStatus.Ok;
    public string? Note { get; set; }

    private double _sum;

    public SensorReading(SensorDescriptor descriptor)
    {
        Descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
    }

    public bool IsStale(TimeSpan maxAge)
        => Availability != DataAvailability.Available
        || LastUpdateUtc == DateTimeOffset.MinValue
        || (DateTimeOffset.UtcNow - LastUpdateUtc) > maxAge;

    public void Update(double? value, DataAvailability availability, DateTimeOffset? timestampUtc = null)
    {
        Availability = availability;
        LastUpdateUtc = timestampUtc ?? DateTimeOffset.UtcNow;
        if (availability != DataAvailability.Available || !value.HasValue
            || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
        {
            Value = null;
            return;
        }

        Value = value.Value;
        Samples++;
        _sum += value.Value;
        Average = _sum / Samples;
        Min = Min.HasValue ? Math.Min(Min.Value, value.Value) : value.Value;
        Max = Max.HasValue ? Math.Max(Max.Value, value.Value) : value.Value;
    }

    public void ResetStatistics()
    {
        Min = null; Max = null; Average = null; Samples = 0; _sum = 0;
    }
}

/// <summary>Snapshot of one sensor for persistence / UI binding.</summary>
public sealed record SensorSnapshot
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public ComponentType Component { get; init; }
    public string ComponentName { get; init; } = string.Empty;
    public SensorKind Kind { get; init; }
    public string Unit { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public double? Value { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? Average { get; init; }
    public DataAvailability Availability { get; init; }
    public DateTimeOffset TimestampUtc { get; init; }
}
