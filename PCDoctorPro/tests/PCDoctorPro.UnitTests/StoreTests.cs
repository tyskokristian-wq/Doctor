using Microsoft.Extensions.Logging.Abstractions;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Infrastructure.Database;

namespace PCDoctorPro.UnitTests;

public sealed class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"pcd_db_{Guid.NewGuid():N}");
    private readonly string _db;

    public StoreTests()
    {
        Directory.CreateDirectory(_dir);
        _db = Path.Combine(_dir, "test.db");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* Best-effort cleanup path: must never throw. */ }
    }

    private static DiagnosticSession Sample(string name) => new()
    {
        Name = name,
        SessionKind = TestKind.QuickCheck,
        StartedAtUtc = DateTimeOffset.UtcNow,
        Status = TestStatus.Completed,
        AppVersion = "1.0.0-test",
        ScoringVersion = "1.0.0",
        Machine = new MachineSnapshot
        {
            Cpu = new CpuInfo { Name = "Test CPU" },
            Memory = new MemoryInfo { TotalBytes = 8UL * 1024 * 1024 * 1024 },
        },
        Results = new TestResultBase[]
        {
            new CpuTestResult { Kind = TestKind.CpuMultiThread, Name = "CPU", Status = TestStatus.Completed, ScoreOpsPerSecond = 1e6 },
        },
        Scores = new ScoreReport
        {
            Overall = new ScoreDetail { Kind = ScoreKind.Overall, Value = 82, State = OverallState.Good },
        },
    };

    [Fact]
    public async Task Save_Load_RoundTrip()
    {
        var store = new SqliteSessionStore(NullLogger<SqliteSessionStore>.Instance, _db);
        var session = Sample("roundtrip");
        await store.SaveAsync(session);
        var loaded = await store.LoadAsync(session.Id);
        Assert.NotNull(loaded);
        Assert.Equal("roundtrip", loaded!.Name);
        Assert.Single(loaded.Results);
        Assert.Equal(82, loaded.Scores!.Overall!.Value);
        Assert.IsType<CpuTestResult>(loaded.Results[0]);
    }

    [Fact]
    public async Task List_FiltersAndSearches()
    {
        var store = new SqliteSessionStore(NullLogger<SqliteSessionStore>.Instance, _db);
        await store.SaveAsync(Sample("alpha"));
        await store.SaveAsync(Sample("beta"));
        var all = await store.ListAsync(new SessionQuery { Limit = 10 });
        Assert.Equal(2, all.Count);
        var filtered = await store.ListAsync(new SessionQuery { SearchText = "alp", Limit = 10 });
        Assert.Single(filtered);
    }

    [Fact]
    public async Task Delete_Removes()
    {
        var store = new SqliteSessionStore(NullLogger<SqliteSessionStore>.Instance, _db);
        var s = Sample("todelete");
        await store.SaveAsync(s);
        Assert.True(await store.DeleteAsync(s.Id));
        Assert.Null(await store.LoadAsync(s.Id));
        Assert.False(await store.DeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Migrations_AreIdempotent()
    {
        var store = new SqliteSessionStore(NullLogger<SqliteSessionStore>.Instance, _db);
        await store.InitializeAsync();
        await store.InitializeAsync(); // second run must be a no-op
        await store.SaveAsync(Sample("after-migrate"));
        var list = await store.ListAsync(new SessionQuery { Limit = 5 });
        Assert.Single(list);
    }

    [Fact]
    public async Task ReferenceStore_SavesAndFindsBaselines()
    {
        var store = new SqliteSessionStore(NullLogger<SqliteSessionStore>.Instance, _db);
        await store.InitializeAsync();
        var refs = new SqliteReferenceDatabase(NullLogger<SqliteReferenceDatabase>.Instance, _db);
        var missing = await refs.FindAsync(ComponentType.Cpu, "No Such CPU", TestKind.CpuMultiThread, "cpu.v1", "hash");
        Assert.Null(missing);
        await refs.SaveUserBaselineAsync(new ReferenceResult
        {
            HardwareModel = "Test CPU 1234", Component = ComponentType.Cpu,
            TestKind = TestKind.CpuMultiThread, AlgorithmVersion = "cpu.v1",
            SettingsHash = "hash", Value = 1e6, Unit = "ops/s", Source = "unit-test",
        });
        var found = await refs.FindAsync(ComponentType.Cpu, "test cpu 1234", TestKind.CpuMultiThread, "cpu.v1", "hash");
        Assert.NotNull(found);
        Assert.True(found!.IsUserBaseline);
    }
}
