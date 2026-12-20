namespace PCDoctorPro.Core.Constants;

public static class AppConstants
{
    public const string AppName = "PC Doctor Pro";
    public const string AppExeName = "PCDoctorPro";
    public const string WorkerExeName = "PCDoctorPro.Worker";
    public const string CompanyName = "PC Doctor Pro";
    public const string ScoringVersion = "1.0.0";
    public const string DatabaseFileName = "pcdoctorpro.db";
    public const string SettingsFileName = "settings.json";
    public const string LogFileName = "pcdoctorpro.log";
    public const string TempFilePrefix = "pcd_bench_";
    public const int MinPasswordSafeTempHeadroomC = 10;
}

public static class SensorSources
{
    public const string LibreHardwareMonitor = "LibreHardwareMonitor";
    public const string Wmi = "WMI";
    public const string WindowsApi = "Windows API";
    public const string Smart = "SMART";
    public const string NvmeHealth = "NVMe Health";
    public const string Mock = "Mock";
}

public static class AlgorithmVersions
{
    public const string CpuV1 = "cpu.v1";
    public const string GpuV1 = "gpu.v1";
    public const string MemoryV1 = "mem.v1";
    public const string StorageV1 = "storage.v1";
    public const string CoolingV1 = "cooling.v1";
    public const string StressV1 = "stress.v1";
}
