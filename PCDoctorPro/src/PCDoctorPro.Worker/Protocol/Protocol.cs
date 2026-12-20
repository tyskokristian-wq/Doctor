using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCDoctorPro.Worker.Protocol;

/// <summary>Host -&gt; worker job description (passed via --job-file to avoid command-line limits).</summary>
public sealed record WorkerJobRequest
{
    public string JobId { get; init; } = Guid.NewGuid().ToString("N");
    public string BenchmarkKind { get; init; } = string.Empty;
    public Dictionary<string, string> Options { get; init; } = new();
    public string PipeName { get; init; } = string.Empty;
    public int HeartbeatMs { get; init; } = 1000;
    public string ResultFile { get; init; } = string.Empty;
}

/// <summary>Worker -&gt; host line-delimited JSON messages over the named pipe.</summary>
public sealed record WorkerMessage
{
    public string Type { get; init; } = string.Empty; // progress | heartbeat | log | error | done
    public double Fraction { get; init; }
    public string Phase { get; init; } = string.Empty;
    public string? Detail { get; init; }
    public string? Payload { get; init; }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
    public static WorkerMessage? FromJson(string json)
    {
        try { return JsonSerializer.Deserialize<WorkerMessage>(json, JsonOptions); }
        catch { return null; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
