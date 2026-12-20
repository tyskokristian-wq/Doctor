using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Infrastructure.Storage;

namespace PCDoctorPro.Infrastructure.Configuration;

/// <summary>Validated, persisted application settings.</summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "ru";
    public string Theme { get; set; } = "Dark";
    public double InterfaceScale { get; set; } = 1.0;
    public bool EnableAnimations { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public string CloseBehavior { get; set; } = "Minimize"; // Minimize | Exit

    public int SensorPollMs { get; set; } = 1000;
    public int ChartHistoryMinutes { get; set; } = 60;
    public string TemperatureUnit { get; set; } = "C"; // C | F

    public int DefaultCpuDurationS { get; set; } = 10;
    public int DefaultCpuRepetitions { get; set; } = 3;
    public int MemoryTestSizeMb { get; set; } = 512;
    public int MemoryReserveMb { get; set; } = 2048;
    public int StorageTestSizeMb { get; set; } = 256;
    public string GpuPreset { get; set; } = "Medium";
    public int GpuWidth { get; set; } = 1920;
    public int GpuHeight { get; set; } = 1080;
    public int GpuDurationS { get; set; } = 30;
    public bool UseWorkerProcess { get; set; } = true;

    public double? CustomCpuTempLimitC { get; set; }
    public double? CustomGpuTempLimitC { get; set; }
    public bool SoundNotifications { get; set; }
    public bool WindowsNotifications { get; set; } = true;
    public bool ConfirmLoadTests { get; set; } = true;

    public string ReportsFolder { get; set; } = string.Empty;
    public string DefaultReportFormat { get; set; } = "Pdf";
    public bool HideSerialNumbers { get; set; } = true;
    public string? OrganizationName { get; set; }
    public string? TechnicianName { get; set; }

    public Core.Scoring.ScoreWeights ScoreWeights { get; set; } = Core.Scoring.ScoreWeights.Default;

    public void Validate()
    {
        Language = Language is "ru" or "en" ? Language : "ru";
        Theme = Theme is "Dark" or "Light" ? Theme : "Dark";
        InterfaceScale = Math.Clamp(InterfaceScale, 0.75, 2.0);
        SensorPollMs = SensorPollMs switch { 500 or 1000 or 2000 or 5000 or 10000 => SensorPollMs, _ => 1000 };
        ChartHistoryMinutes = Math.Clamp(ChartHistoryMinutes, 1, 360);
        TemperatureUnit = TemperatureUnit is "C" or "F" ? TemperatureUnit : "C";
        DefaultCpuDurationS = Math.Clamp(DefaultCpuDurationS, 2, 600);
        DefaultCpuRepetitions = Math.Clamp(DefaultCpuRepetitions, 1, 11);
        MemoryTestSizeMb = Math.Clamp(MemoryTestSizeMb, 64, 16384);
        MemoryReserveMb = Math.Clamp(MemoryReserveMb, 512, 32768);
        StorageTestSizeMb = StorageTestSizeMb switch { 64 or 256 or 512 or 1024 or 2048 or 4096 => StorageTestSizeMb, _ => 256 };
        GpuDurationS = Math.Clamp(GpuDurationS, 5, 300);
        if (CustomCpuTempLimitC is < 50 or > 110) CustomCpuTempLimitC = null;
        if (CustomGpuTempLimitC is < 50 or > 110) CustomGpuTempLimitC = null;
        try { ScoreWeights.Validate(); } catch { ScoreWeights = Core.Scoring.ScoreWeights.Default; }
        if (string.IsNullOrWhiteSpace(ReportsFolder)) ReportsFolder = AppPaths.ReportsDirectory;
    }
}

public sealed class SettingsService
{
    private readonly ILogger<SettingsService> _log;
    private readonly string _path;
    private readonly object _lock = new();

    public AppSettings Current { get; private set; } = new();

    public SettingsService(ILogger<SettingsService> log, string? path = null)
    {
        _log = log;
        _path = path ?? AppPaths.SettingsPath;
    }

    public AppSettings Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(_path))
                {
                    var json = File.ReadAllText(_path);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                    if (loaded is not null)
                    {
                        loaded.Validate();
                        Current = loaded;
                        return Current;
                    }
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Settings file is corrupt; using defaults ({Path})", _path);
            }
            Current = new AppSettings();
            Current.Validate();
            return Current;
        }
    }

    public void Save(AppSettings? settings = null)
    {
        lock (_lock)
        {
            if (settings is not null) Current = settings;
            Current.Validate();
            var json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _path, overwrite: true);
        }
    }

    public void ResetToDefaults()
    {
        lock (_lock)
        {
            Current = new AppSettings();
            Current.Validate();
            Save();
        }
    }
}
