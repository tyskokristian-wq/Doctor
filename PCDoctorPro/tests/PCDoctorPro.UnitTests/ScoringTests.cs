using PCDoctorPro.Core.Diagnostics;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Core.Scoring;

namespace PCDoctorPro.UnitTests;

public sealed class ScoringTests
{
    private readonly ScoringEngine _engine = new();

    [Fact]
    public void EmptySession_HasNoScores()
    {
        var session = new DiagnosticSession { SessionKind = TestKind.QuickCheck };
        var report = _engine.ScoreSession(session);
        Assert.Null(report.Overall?.Value);
        Assert.Equal(OverallState.InsufficientData, report.Overall?.State);
        Assert.Null(report.Performance?.Value);
        Assert.Null(report.Cooling?.Value);
    }

    [Fact]
    public void CriticalStorage_CapsOverallScore()
    {
        var drive = new StorageInfo
        {
            Model = "BAD", SizeBytes = 100, FreeBytes = 50,
            SmartOk = false, CriticalWarnings = new[] { "failure" },
        };
        var session = new DiagnosticSession
        {
            Machine = new MachineSnapshot { Storage = new[] { drive } },
            Results = new TestResultBase[]
            {
                new CpuTestResult { Kind = TestKind.CpuMultiThread, Status = TestStatus.Completed, ScoreOpsPerSecond = 1e9, StabilityPct = 99 },
            },
        };
        var report = _engine.ScoreSession(session);
        Assert.NotEmpty(report.CriticalFlags);
        Assert.True(report.Overall?.Value <= 24);
    }

    [Fact]
    public void MemoryErrors_ProduceCriticalFlag()
    {
        var session = new DiagnosticSession
        {
            Results = new TestResultBase[]
            {
                new MemoryTestResult { Kind = TestKind.MemoryIntegrity, Status = TestStatus.CompletedWithWarnings, Errors = 3 },
            },
        };
        var report = _engine.ScoreSession(session);
        Assert.Contains(report.CriticalFlags, f => f.Contains("Memory"));
        Assert.True(report.Overall?.Value <= 24);
    }

    [Fact]
    public void CoolingScore_ExplainsItself()
    {
        var result = new CoolingTestResult
        {
            Component = ComponentType.Cpu, ComponentName = "CPU",
            Status = TestStatus.Completed,
            IdleTempC = 40, LoadTempC = 75, MaxTempC = 78,
            ThermalLimitC = 100, LimitSource = ThermalLimitSource.LocalDatabase,
            HeadroomC = 22, RecoveryTimeS = 45, FanResponseScore = 80,
            PerformanceLossPct = 3, ThrottlingDetected = false,
        };
        var detail = _engine.ScoreCooling(result, ThermalProfiles.For(ThermalProfileKind.DesktopCpu));
        Assert.NotNull(detail.Value);
        Assert.InRange(detail.Value.Value, 0, 100);
        Assert.NotEmpty(detail.Contributions);
        Assert.NotEmpty(detail.Weights);
        Assert.False(string.IsNullOrWhiteSpace(detail.Explanation));
        Assert.True(detail.Coverage > 0.9);
    }

    [Fact]
    public void CoolingScore_WithoutData_IsNull_NotZero()
    {
        var result = new CoolingTestResult
        {
            Component = ComponentType.Cpu, ComponentName = "CPU",
            Status = TestStatus.Blocked,
        };
        var detail = _engine.ScoreCooling(result, ThermalProfiles.For(ThermalProfileKind.DesktopCpu));
        Assert.Null(detail.Value);
        Assert.NotEmpty(detail.MissingData);
    }

    [Theory]
    [InlineData(95, OverallState.Excellent)]
    [InlineData(85, OverallState.Good)]
    [InlineData(75, OverallState.Fair)]
    [InlineData(60, OverallState.NeedsAttention)]
    [InlineData(30, OverallState.Poor)]
    [InlineData(10, OverallState.Critical)]
    public void StateBuckets_AreCorrect(double score, OverallState expected)
        => Assert.Equal(expected, _engine.StateForScore(score));

    [Fact]
    public void ComparePerformance_HigherIsBetter()
    {
        var reference = new ReferenceResult { Value = 100, HigherIsBetter = true, Source = "test" };
        var cmp = _engine.ComparePerformance(108, reference, "fps");
        Assert.True(cmp.HasReference);
        Assert.Equal(108, cmp.RatioPct, precision: 6);
        Assert.Equal(100, cmp.Score); // capped, raw ratio preserved
    }

    [Fact]
    public void ComparePerformance_LowerIsBetter()
    {
        var reference = new ReferenceResult { Value = 10, HigherIsBetter = false, Source = "test" };
        var cmp = _engine.ComparePerformance(20, reference, "ms");
        Assert.Equal(50, cmp.RatioPct, precision: 6);
    }

    [Fact]
    public void ComparePerformance_NoReference_Explains()
    {
        var cmp = _engine.ComparePerformance(123, null, "ops");
        Assert.False(cmp.HasReference);
        Assert.Null(cmp.Score);
        Assert.Contains("No comparable reference", cmp.Explanation);
    }

    [Fact]
    public void ComparePerformance_InvalidInputs_DoNotThrow()
    {
        var reference = new ReferenceResult { Value = 0, HigherIsBetter = true };
        var cmp = _engine.ComparePerformance(double.NaN, reference, "x");
        Assert.False(cmp.HasReference);
    }

    [Fact]
    public void NormalizeWeights_SumsToOne()
    {
        var weights = new Dictionary<string, double> { ["a"] = 0.3, ["b"] = 0.3, ["c"] = 0.4 };
        var norm = Statistics.NormalizeWeights(weights, new HashSet<string> { "a", "c" });
        Assert.Equal(1, norm.Values.Sum(), precision: 9);
        Assert.DoesNotContain("b", norm.Keys);
    }

    [Fact]
    public void NormalizeWeights_EmptyAvailable_ReturnsEmpty()
    {
        var weights = new Dictionary<string, double> { ["a"] = 0.5 };
        Assert.Empty(Statistics.NormalizeWeights(weights, new HashSet<string>()));
    }

    [Fact]
    public void Statistics_Describe_HandlesSinglesAndEmpty()
    {
        var empty = Statistics.Describe(Array.Empty<double>(), "x");
        Assert.Equal(0, empty.Samples);
        var single = Statistics.Describe(new[] { 5.0 }, "x");
        Assert.Equal(5, single.Mean);
        Assert.Equal(0, single.StdDev);
    }

    [Theory]
    [InlineData(86000, 86000, 100, 0)]
    [InlineData(86000, 43000, 50, 50)]
    [InlineData(86000, 90000, 104.65, 0)] // above design: clamped display, zero wear
    public void BatteryWear_Calculates(int design, int full, double health, double wear)
    {
        var (h, w) = BatteryInfo.CalculateWear(design, full);
        Assert.Equal(health, h!.Value, precision: 1);
        Assert.Equal(wear, w!.Value, precision: 1);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(null, 100)]
    [InlineData(100, null)]
    [InlineData(-5, 100)]
    public void BatteryWear_Invalid_ReturnsNull(int? design, int? full)
    {
        var (h, w) = BatteryInfo.CalculateWear(design, full);
        Assert.Null(h);
        Assert.Null(w);
    }

    [Fact]
    public void RecommendationEngine_FlagsCriticalStorage()
    {
        var engine = new RecommendationEngine();
        var session = new DiagnosticSession
        {
            Machine = new MachineSnapshot
            {
                Storage = new[] { new StorageInfo { Model = "D", SizeBytes = 100, FreeBytes = 90, SmartOk = false } },
            },
        };
        var recs = engine.Analyze(session);
        Assert.Contains(recs, r => r.Severity == Severity.Critical && r.RuleId == "STORAGE_CRITICAL");
    }

    [Fact]
    public void RecommendationEngine_NoSensors_Explains()
    {
        var engine = new RecommendationEngine();
        var recs = engine.Analyze(new DiagnosticSession());
        Assert.Contains(recs, r => r.RuleId == "SENSORS_NONE");
    }

    [Fact]
    public void Guard_MasksSerials()
    {
        Assert.Equal("••••", Guard.MaskSerial("AB"));
        Assert.Equal("••••3456", Guard.MaskSerial("12343456"));
        Assert.Equal("—", Guard.MaskSerial(null));
    }
}
