using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.Core.Models;

/// <summary>One measured sample during a test (temperatures, clocks, power...).</summary>
public sealed record StabilitySample
{
    public DateTimeOffset TimestampUtc { get; init; }
    public double ElapsedSeconds { get; init; }
    public double? CpuTempC { get; init; }
    public double? GpuTempC { get; init; }
    public double? CpuClockMhz { get; init; }
    public double? GpuClockMhz { get; init; }
    public double? CpuLoadPct { get; init; }
    public double? GpuLoadPct { get; init; }
    public double? CpuPowerW { get; init; }
    public double? GpuPowerW { get; init; }
    public double? FanRpm { get; init; }
    public double? Score { get; init; }
}

/// <summary>Statistics over repeated measurements.</summary>
public sealed record MeasurementStatistics
{
    public int Samples { get; init; }
    public double Mean { get; init; }
    public double Median { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public double StdDev { get; init; }
    public double CoefficientOfVariationPct { get; init; }
    public string Unit { get; init; } = string.Empty;
}

public abstract record TestResultBase
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public TestKind Kind { get; init; }
    public string Name { get; init; } = string.Empty;
    public string AlgorithmVersion { get; init; } = string.Empty;
    public TestStatus Status { get; init; } = TestStatus.NotStarted;
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset? FinishedAtUtc { get; init; }
    public TimeSpan? Duration { get; init; }
    public string SettingsSummary { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
    public string? TechnicalDetails { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<StabilitySample> Timeline { get; init; } = Array.Empty<StabilitySample>();
    public double? MaxCpuTempC { get; init; }
    public double? MaxGpuTempC { get; init; }
    public ThrottleEvidence ThrottleEvidence { get; init; } = ThrottleEvidence.None;
    public bool ThrottlingDetected { get; init; }
}

public sealed record CpuTestResult : TestResultBase
{
    public double? ScoreOpsPerSecond { get; init; }
    public double? SingleThreadOps { get; init; }
    public double? MultiThreadOps { get; init; }
    public double? ScalingEfficiencyPct { get; init; }
    public MeasurementStatistics? Repetitions { get; init; }
    public double? WarmupLossPct { get; init; }
    public double? StabilityPct { get; init; }
    public int ThreadsUsed { get; init; }
    public bool IntegrityVerified { get; init; }
    public long ChecksumMismatches { get; init; }
}

public sealed record GpuTestResult : TestResultBase
{
    public int GpuIndex { get; init; }
    public string GpuName { get; init; } = string.Empty;
    public int Width { get; init; }
    public int Height { get; init; }
    public string QualityPreset { get; init; } = string.Empty;
    public double? AvgFps { get; init; }
    public double? MinFps { get; init; }
    public double? MaxFps { get; init; }
    public double? P1LowFps { get; init; }
    public double? P01LowFps { get; init; }
    public double? AvgFrameTimeMs { get; init; }
    public double? FrameTimeStdDevMs { get; init; }
    public double? FrameStabilityPct { get; init; }
    public long FramesRendered { get; init; }
    public double? MaxPowerW { get; init; }
    public double? ClockDropPct { get; init; }
    public double? WarmupLossPct { get; init; }
    public string RenderApi { get; init; } = string.Empty;
    public bool IsSoftwareRendering { get; init; }
}

public sealed record MemoryTestResult : TestResultBase
{
    public double? ReadMBps { get; init; }
    public double? WriteMBps { get; init; }
    public double? CopyMBps { get; init; }
    public double? LatencyNs { get; init; }
    public ulong BytesTested { get; init; }
    public int Passes { get; init; }
    public long Errors { get; init; }
    public bool IntegrityVerified { get; init; }
}

public sealed record StorageTestResult : TestResultBase
{
    public int StorageIndex { get; init; }
    public string DriveModel { get; init; } = string.Empty;
    public string TestPath { get; init; } = string.Empty;
    public long TestFileBytes { get; init; }
    public double? SeqReadMBps { get; init; }
    public double? SeqWriteMBps { get; init; }
    public double? RandReadMBps { get; init; }
    public double? RandWriteMBps { get; init; }
    public double? RandReadIops { get; init; }
    public double? RandWriteIops { get; init; }
    public double? AvgLatencyUs { get; init; }
    public bool WriteTestPerformed { get; init; }
    public bool TempFileCleanedUp { get; init; }
}

public sealed record CoolingTestResult : TestResultBase
{
    public ComponentType Component { get; init; }
    public string ComponentName { get; init; } = string.Empty;
    public double? IdleTempC { get; init; }
    public double? LoadTempC { get; init; }
    public double? MaxTempC { get; init; }
    public double? ThermalLimitC { get; init; }
    public ThermalLimitSource LimitSource { get; init; }
    public double? HeadroomC { get; init; }
    public double? HeatUpRateCps { get; init; }
    public double? CoolDownRateCps { get; init; }
    public double? TimeToSteadyStateS { get; init; }
    public double? RecoveryTimeS { get; init; }
    public double? FanResponseScore { get; init; }
    public double? PerformanceLossPct { get; init; }
}

public sealed record StressTestResult : TestResultBase
{
    public string Profile { get; init; } = string.Empty;
    public int LoadPercent { get; init; }
    public TimeSpan TargetDuration { get; init; }
    public SafetyStopReason StopReason { get; init; }
    public long ComputeErrors { get; init; }
    public bool LimitsVerified { get; init; }
}

/// <summary>Full diagnostic session: machine + all test results + scores + recommendations.</summary>
public sealed record DiagnosticSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = string.Empty;
    public TestKind SessionKind { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset? FinishedAtUtc { get; init; }
    public TimeSpan? Duration { get; init; }
    public TestStatus Status { get; init; }
    public string AppVersion { get; init; } = string.Empty;
    public string ScoringVersion { get; init; } = string.Empty;
    public MachineSnapshot Machine { get; init; } = new();
    public IReadOnlyList<TestResultBase> Results { get; init; } = Array.Empty<TestResultBase>();
    public ScoreReport? Scores { get; init; }
    public IReadOnlyList<Recommendation> Recommendations { get; init; } = Array.Empty<Recommendation>();
    public IReadOnlyList<AppAlert> Alerts { get; init; } = Array.Empty<AppAlert>();
    public string Notes { get; init; } = string.Empty;
    public string SettingsJson { get; init; } = string.Empty;
}

/// <summary>Lightweight session header for history lists.</summary>
public sealed record DiagnosticSessionHeader
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public TestKind SessionKind { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public TimeSpan? Duration { get; init; }
    public TestStatus Status { get; init; }
    public double? OverallScore { get; init; }
    public int CriticalCount { get; init; }
    public int WarningCount { get; init; }
    public string MachineSummary { get; init; } = string.Empty;
}
