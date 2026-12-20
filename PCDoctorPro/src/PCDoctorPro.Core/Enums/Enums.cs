namespace PCDoctorPro.Core.Enums;

/// <summary>Hardware component categories.</summary>
public enum ComponentType
{
    Unknown = 0,
    Cpu = 1,
    Gpu = 2,
    Memory = 3,
    Storage = 4,
    Motherboard = 5,
    Cooling = 6,
    PowerSupply = 7,
    Battery = 8,
    Network = 9,
    System = 10
}

/// <summary>Sensor measurement kinds.</summary>
public enum SensorKind
{
    Unknown = 0,
    Temperature = 1,
    Load = 2,
    Clock = 3,
    Voltage = 4,
    Power = 5,
    Current = 6,
    FanSpeed = 7,
    FanControl = 8,
    DataSize = 9,
    DataRate = 10,
    Level = 11,
    Frequency = 12,
    Latency = 13,
    Health = 14
}

/// <summary>Availability/validity of a reading.</summary>
public enum DataAvailability
{
    Available = 0,
    NotSupported = 1,
    NoSensor = 2,
    AccessDenied = 3,
    Stale = 4,
    Error = 5,
    Unknown = 6
}

/// <summary>Sensor health status.</summary>
public enum SensorStatus
{
    Ok = 0,
    Warning = 1,
    Critical = 2,
    Unavailable = 3,
    Stale = 4
}

/// <summary>Diagnostic severity / alert level.</summary>
public enum Severity
{
    Info = 0,
    Ok = 1,
    Warning = 2,
    Error = 3,
    Critical = 4
}

/// <summary>Kinds of tests and diagnostics.</summary>
public enum TestKind
{
    Unknown = 0,
    QuickCheck = 1,
    FullDiagnostics = 2,
    CustomDiagnostics = 3,
    CpuSingleThread = 10,
    CpuMultiThread = 11,
    CpuInteger = 12,
    CpuFloatingPoint = 13,
    CpuArray = 14,
    CpuMatrix = 15,
    CpuStability = 16,
    GpuRender = 20,
    GpuStress = 21,
    MemoryBandwidth = 30,
    MemoryLatency = 31,
    MemoryIntegrity = 32,
    StorageSequentialRead = 40,
    StorageSequentialWrite = 41,
    StorageRandomRead = 42,
    StorageRandomWrite = 43,
    StorageLatency = 44,
    CoolingCheck = 50,
    StabilityCheck = 51,
    StressCpu = 60,
    StressGpu = 61,
    StressMemory = 62,
    StressCombined = 63,
    BatteryCheck = 70,
    SmartCheck = 71,
    MonitoringOnly = 80
}

/// <summary>Lifecycle of a test run.</summary>
public enum TestStatus
{
    NotStarted = 0,
    Running = 1,
    Completed = 2,
    CompletedWithWarnings = 3,
    Cancelled = 4,
    Failed = 5,
    Skipped = 6,
    Blocked = 7,
    SafetyStopped = 8
}

/// <summary>Overall computer condition buckets.</summary>
public enum OverallState
{
    NoData = 0,
    NotTested = 1,
    NotSupported = 2,
    Cancelled = 3,
    Failed = 4,
    InsufficientData = 5,
    Critical = 6,
    Poor = 7,
    NeedsAttention = 8,
    Fair = 9,
    Good = 10,
    Excellent = 11
}

/// <summary>Score kinds produced by the scoring engine.</summary>
public enum ScoreKind
{
    Performance = 0,
    Cooling = 1,
    Health = 2,
    Stability = 3,
    Overall = 4,
    Confidence = 5,
    Coverage = 6
}

/// <summary>Temperature profile families.</summary>
public enum ThermalProfileKind
{
    Unknown = 0,
    DesktopCpu = 1,
    MobileCpu = 2,
    DesktopGpu = 3,
    MobileGpu = 4,
    IntegratedGpu = 5,
    SataSsd = 6,
    NvmeSsd = 7,
    Hdd = 8,
    Motherboard = 9,
    Vrm = 10
}

/// <summary>Source of a thermal limit.</summary>
public enum ThermalLimitSource
{
    Unknown = 0,
    HardwareSensor = 1,
    VendorDocumented = 2,
    LocalDatabase = 3,
    ConservativeFallback = 4
}

/// <summary>Reasons for performance limitation / throttling evidence.</summary>
[Flags]
public enum ThrottleEvidence
{
    None = 0,
    HighTemperature = 1,
    FrequencyDropUnderLoad = 2,
    PowerLimitFlag = 4,
    PerformanceDropAfterWarmup = 8,
    HardwareThrottleFlag = 16,
    ClockUnstable = 32
}

/// <summary>Report detail levels.</summary>
public enum ReportKind
{
    Summary = 0,
    Detailed = 1,
    Technical = 2,
    ServiceCenter = 3
}

/// <summary>Export formats.</summary>
public enum ReportFormat
{
    Pdf = 0,
    Html = 1,
    Json = 2,
    Csv = 3
}

/// <summary>GPU vendors.</summary>
public enum GpuVendor
{
    Unknown = 0,
    Nvidia = 1,
    Amd = 2,
    Intel = 3,
    Microsoft = 4,
    Other = 5
}

/// <summary>Storage media kinds.</summary>
public enum StorageMediaType
{
    Unknown = 0,
    Hdd = 1,
    SataSsd = 2,
    NvmeSsd = 3,
    USas = 4,
    Usb = 5,
    Other = 6
}

/// <summary>Memory module technologies.</summary>
public enum MemoryTechnology
{
    Unknown = 0,
    Ddr3 = 1,
    Ddr4 = 2,
    Ddr5 = 3,
    Lpddr3 = 4,
    Lpddr4 = 5,
    Lpddr5 = 6,
    Other = 7
}

/// <summary>Battery / AC power source.</summary>
public enum PowerSourceKind
{
    Unknown = 0,
    Ac = 1,
    Battery = 2
}

/// <summary>Chassis kinds (subset of SMBIOS).</summary>
public enum ChassisKind
{
    Unknown = 0,
    Desktop = 1,
    Laptop = 2,
    AllInOne = 3,
    MiniPc = 4,
    Server = 5,
    Other = 6
}

/// <summary>Safety stop reasons.</summary>
public enum SafetyStopReason
{
    None = 0,
    TemperatureLimit = 1,
    CriticalSensorLost = 2,
    StaleSensorData = 3,
    ComputeError = 4,
    LowMemory = 5,
    Timeout = 6,
    WorkerUnresponsive = 7,
    WorkerExited = 8,
    HostShutdown = 9,
    LinkLost = 10,
    UserRequested = 11,
    ConfigurationUnsafe = 12
}
