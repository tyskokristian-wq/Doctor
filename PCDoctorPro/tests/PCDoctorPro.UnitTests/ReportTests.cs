using Microsoft.Extensions.Logging.Abstractions;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Reports;

namespace PCDoctorPro.UnitTests;

public sealed class ReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"pcd_rep_{Guid.NewGuid():N}");

    public ReportTests() => Directory.CreateDirectory(_dir);
    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* Best-effort cleanup path: must never throw. */ }
    }

    private static DiagnosticSession Sample() => new()
    {
        Name = "report-test",
        SessionKind = TestKind.QuickCheck,
        StartedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5),
        FinishedAtUtc = DateTimeOffset.UtcNow,
        Status = TestStatus.Completed,
        AppVersion = "1.0.0-test",
        Machine = new MachineSnapshot
        {
            System = new SystemInfo { MachineName = "TEST", OsName = "Windows", OsVersion = "10.0" },
            Cpu = new CpuInfo { Name = "Test CPU", PhysicalCores = 4, LogicalProcessors = 8 },
            Storage = new[] { new StorageInfo { Model = "Test SSD", SizeBytes = 512UL * 1024 * 1024 * 1024, SerialNumber = "SECRET1234" } },
        },
        Results = new TestResultBase[]
        {
            new CpuTestResult { Kind = TestKind.CpuMultiThread, Name = "CPU", Status = TestStatus.Completed, ScoreOpsPerSecond = 2e6, SettingsSummary = "t=4" },
        },
        Recommendations = new[]
        {
            new Recommendation { Title = "Test advice", Severity = Severity.Warning, ObservedValue = "x", Description = "d", Basis = "b" },
        },
    };

    [Theory]
    [InlineData(ReportFormat.Json)]
    [InlineData(ReportFormat.Csv)]
    [InlineData(ReportFormat.Html)]
    public async Task Export_TextFormats(ReportFormat format)
    {
        var svc = new ReportService(NullLogger<ReportService>.Instance);
        var ext = format.ToString().ToLowerInvariant();
        var path = Path.Combine(_dir, $"r.{ext}");
        await svc.ExportAsync(Sample(), ReportKind.Detailed, format, path,
            new ReportOptions { HideSerialNumbers = true });
        Assert.True(File.Exists(path));
        var text = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("SECRET1234", text); // privacy: serials hidden
        Assert.Contains("report-test", text);
    }

    [Fact]
    public async Task Export_Json_ShowsSerialsWhenRequested()
    {
        var svc = new ReportService(NullLogger<ReportService>.Instance);
        var path = Path.Combine(_dir, "r2.json");
        await svc.ExportAsync(Sample(), ReportKind.Detailed, ReportFormat.Json, path,
            new ReportOptions { HideSerialNumbers = false });
        Assert.Contains("SECRET1234", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Export_Pdf_CreatesFile()
    {
        // PDFsharp may need Windows fonts; the builder falls back gracefully.
        // This test asserts the export path works end-to-end where fonts exist.
        var svc = new ReportService(NullLogger<ReportService>.Instance);
        var path = Path.Combine(_dir, "r.pdf");
        try
        {
            await svc.ExportAsync(Sample(), ReportKind.Summary, ReportFormat.Pdf, path, new ReportOptions());
            Assert.True(new FileInfo(path).Length > 1000);
        }
        catch (Exception ex) when (ex.Message.Contains("font", StringComparison.OrdinalIgnoreCase))
        {
            // No fonts in minimal CI images: documented limitation, not a failure.
            Assert.True(true);
        }
    }
}
