using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Core.Interfaces;

/// <summary>Static hardware inventory provider.</summary>
public interface IHardwareProvider
{
    string ProviderName { get; }
    int Priority { get; }
    bool IsAvailable { get; }
    Task<SystemInfo> GetSystemInfoAsync(CancellationToken ct = default);
    Task<CpuInfo> GetCpuInfoAsync(CancellationToken ct = default);
    Task<IReadOnlyList<GpuInfo>> GetGpuInfoAsync(CancellationToken ct = default);
    Task<MemoryInfo> GetMemoryInfoAsync(CancellationToken ct = default);
    Task<IReadOnlyList<StorageInfo>> GetStorageInfoAsync(CancellationToken ct = default);
    Task<MotherboardInfo> GetMotherboardInfoAsync(CancellationToken ct = default);
    Task<BatteryInfo?> GetBatteryInfoAsync(CancellationToken ct = default);
}

/// <summary>Live sensor polling service.</summary>
public interface ISensorService : IDisposable
{
    event EventHandler<SensorUpdatedEventArgs>? SensorsUpdated;
    IReadOnlyList<SensorReading> Sensors { get; }
    bool IsRunning { get; }
    TimeSpan PollInterval { get; set; }
    Task StartAsync(CancellationToken ct = default);
    Task StopAsync();
    Task RefreshOnceAsync(CancellationToken ct = default);
    SensorReading? Find(string sensorId);
    IReadOnlyList<SensorReading> FindByKind(SensorKind kind, ComponentType? component = null);
    void ResetMinMax();
}

public sealed class SensorUpdatedEventArgs : EventArgs
{
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;
    public int UpdatedCount { get; init; }
}

/// <summary>Single benchmark/test implementation.</summary>
public interface IBenchmark
{
    TestKind Kind { get; }
    string Name { get; }
    string AlgorithmVersion { get; }
    string Description { get; }
    bool RequiresAdmin { get; }
    bool IsDestructive { get; }
    bool RequiresUserConfirmation { get; }
    Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct = default);
    Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct = default);
}

public sealed record BenchmarkCapability
{
    public bool CanRun { get; init; }
    public string Reason { get; init; } = string.Empty;
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public static BenchmarkCapability Ok(params string[] warnings) => new() { CanRun = true, Warnings = warnings };
    public static BenchmarkCapability Blocked(string reason) => new() { CanRun = false, Reason = reason };
}

public sealed record BenchmarkContext
{
    public MachineSnapshot Machine { get; init; } = new();
    public ISensorService? Sensors { get; init; }
    public ISafetyMonitor? Safety { get; init; }
    public string WorkingDirectory { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> Options { get; init; }
        = new Dictionary<string, string>();
    public bool IsAdministrator { get; init; }

    public string GetOption(string key, string defaultValue = "")
        => Options.TryGetValue(key, out var v) ? v : defaultValue;
    public int GetOptionInt(string key, int defaultValue)
        => Options.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : defaultValue;
    public double GetOptionDouble(string key, double defaultValue)
        => Options.TryGetValue(key, out var v)
           && double.TryParse(v, System.Globalization.NumberStyles.Any,
               System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : defaultValue;
}

public sealed record BenchmarkProgress
{
    public double Fraction { get; init; }
    public string Phase { get; init; } = string.Empty;
    public string? Detail { get; init; }
    public TimeSpan? EstimatedRemaining { get; init; }
}

/// <summary>Independent safety monitor for load tests.</summary>
public interface ISafetyMonitor : IDisposable
{
    event EventHandler<SafetyStopEventArgs>? SafetyStopRequested;
    bool IsArmed { get; }
    SafetyStopReason StopReason { get; }
    string StopDetails { get; }
    void Arm(SafetyLimits limits);
    void Disarm();
    void ReportComputeError(string message);
    void ReportWorkerHeartbeat();
    SafetyState GetState();
}

public sealed record SafetyLimits
{
    public double? CpuTempLimitC { get; init; }
    public double? GpuTempLimitC { get; init; }
    public double? StorageTempLimitC { get; init; }
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan SensorTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan WorkerTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public long MinFreeMemoryBytes { get; init; } = 512L * 1024 * 1024;
    public int MaxComputeErrors { get; init; } = 1;
    public bool RequireCpuTempSensor { get; init; } = true;
    public bool RequireGpuTempSensor { get; init; }
}

public sealed record SafetyState
{
    public bool IsArmed { get; init; }
    public SafetyStopReason StopReason { get; init; }
    public string StopDetails { get; init; } = string.Empty;
    public TimeSpan Elapsed { get; init; }
    public double? HottestCpuC { get; init; }
    public double? HottestGpuC { get; init; }
}

public sealed class SafetyStopEventArgs : EventArgs
{
    public SafetyStopReason Reason { get; init; }
    public string Details { get; init; } = string.Empty;
}

/// <summary>Scoring engine entry point.</summary>
public interface IScoringService
{
    string Version { get; }
    ScoreReport ScoreSession(DiagnosticSession session, ScoreWeights? weights = null);
    ScoreDetail ScoreCooling(CoolingTestResult result, ThermalProfile profile);
    PerformanceComparison ComparePerformance(double measured, ReferenceResult? reference, string unit);
    OverallState StateForScore(double? score);
}

/// <summary>Recommendation engine entry point.</summary>
public interface IRecommendationEngine
{
    IReadOnlyList<Recommendation> Analyze(DiagnosticSession session);
    IReadOnlyList<Recommendation> AnalyzeLive(MachineSnapshot machine, IReadOnlyList<SensorReading> sensors);
}

/// <summary>Diagnostic history store.</summary>
public interface IDiagnosticSessionStore
{
    Task<Guid> SaveAsync(DiagnosticSession session, CancellationToken ct = default);
    Task<DiagnosticSession?> LoadAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<DiagnosticSessionHeader>> ListAsync(SessionQuery query, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<int> DeleteAllAsync(CancellationToken ct = default);
    Task<long> GetDatabaseBytesAsync(CancellationToken ct = default);
}

public sealed record SessionQuery
{
    public DateTimeOffset? FromUtc { get; init; }
    public DateTimeOffset? ToUtc { get; init; }
    public TestKind? Kind { get; init; }
    public string? SearchText { get; init; }
    public int Limit { get; init; } = 200;
    public int Offset { get; init; }
}

/// <summary>Reference (baseline) performance database.</summary>
public interface IReferenceDatabase
{
    Task<ReferenceResult?> FindAsync(ComponentType component, string model, TestKind kind,
        string algorithmVersion, string settingsHash, CancellationToken ct = default);
    Task SaveUserBaselineAsync(ReferenceResult reference, CancellationToken ct = default);
    Task<IReadOnlyList<ReferenceResult>> ListUserBaselinesAsync(CancellationToken ct = default);
}

/// <summary>Report generation.</summary>
public interface IReportService
{
    Task<string> ExportAsync(DiagnosticSession session, ReportKind kind, ReportFormat format,
        string outputPath, ReportOptions options, CancellationToken ct = default);
}

public sealed record ReportOptions
{
    public bool HideSerialNumbers { get; init; } = true;
    public string? OrganizationName { get; init; }
    public string? TechnicianName { get; init; }
    public string? WorkOrder { get; init; }
    public string? ClientName { get; init; }
    public string? DeviceModel { get; init; }
    public string? TechnicianComment { get; init; }
    public string? TechnicianVerdict { get; init; }
    public string Language { get; init; } = "ru";
}
