using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.UnitTests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"pcd_test_{Guid.NewGuid():N}");

    public SettingsTests() => Directory.CreateDirectory(_dir);
    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* Best-effort cleanup path: must never throw. */ }
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var svc = new SettingsService(Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance,
            Path.Combine(_dir, "settings.json"));
        var s = svc.Load();
        Assert.Equal("ru", s.Language);
        Assert.Equal(1000, s.SensorPollMs);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ not json !!!");
        var svc = new SettingsService(Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance, path);
        var s = svc.Load();
        Assert.Equal("ru", s.Language);
    }

    [Fact]
    public void Save_RoundTrips()
    {
        var path = Path.Combine(_dir, "settings.json");
        var svc = new SettingsService(Microsoft.Extensions.Logging.Abstractions.NullLogger<SettingsService>.Instance, path);
        var s = svc.Load();
        s.Language = "en";
        s.SensorPollMs = 500;
        svc.Save(s);
        var reloaded = svc.Load();
        Assert.Equal("en", reloaded.Language);
        Assert.Equal(500, reloaded.SensorPollMs);
    }

    [Fact]
    public void Validate_ClampsInvalidValues()
    {
        var s = new AppSettings { SensorPollMs = 123, Language = "xx", CustomCpuTempLimitC = 500 };
        s.Validate();
        Assert.Equal(1000, s.SensorPollMs);
        Assert.Equal("ru", s.Language);
        Assert.Null(s.CustomCpuTempLimitC);
    }
}
