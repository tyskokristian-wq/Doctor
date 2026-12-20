using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Benchmarks.CPU;
using PCDoctorPro.Benchmarks.GPU;
using PCDoctorPro.Benchmarks.Memory;
using PCDoctorPro.Benchmarks.Safety;
using PCDoctorPro.Benchmarks.Storage;
using PCDoctorPro.Benchmarks.StressTests;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Diagnostics;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Exceptions;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Core.Scoring;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.Services;

/// <summary>
/// Builds and runs Quick / Full / Custom diagnostics, saving each stage
/// independently so a later failure never loses earlier results.
/// </summary>
public sealed class TestOrchestrator
{
    private readonly ILogger<TestOrchestrator> _log;
    private readonly ILoggerFactory _logFactory;
    private readonly CompositeHardwareProvider _hardware;
    private readonly ISensorService _sensors;
    private readonly IScoringService _scoring;
    private readonly IRecommendationEngine _recommendations;
    private readonly IDiagnosticSessionStore _store;
    private readonly SettingsService _settings;
    private readonly WorkerClient _worker;
    private readonly NotificationService _notifications;

    public TestOrchestrator(
        ILogger<TestOrchestrator> log, ILoggerFactory logFactory,
        CompositeHardwareProvider hardware, ISensorService sensors,
        IScoringService scoring, IRecommendationEngine recommendations,
        IDiagnosticSessionStore store, SettingsService settings,
        WorkerClient worker, NotificationService notifications)
    {
        _log = log; _logFactory = logFactory; _hardware = hardware; _sensors = sensors;
        _scoring = scoring; _recommendations = recommendations; _store = store;
        _settings = settings; _worker = worker; _notifications = notifications;
    }

    public sealed record TestPlanItem(TestKind Kind, string DisplayName, Dictionary<string, string> Options, bool UseWorker);

    public IReadOnlyList<TestPlanItem> QuickPlan()
    {
        var s = _settings.Current;
        return new List<TestPlanItem>
        {
            new(TestKind.CpuMultiThread, "CPU short test",
                new() { ["duration_s"] = "8", ["repetitions"] = "2" }, true),
            new(TestKind.MemoryBandwidth, "Memory short test",
                new() { ["size_mb"] = "256", ["reserve_mb"] = s.MemoryReserveMb.ToString() }, true),
        };
    }

    public IReadOnlyList<TestPlanItem> FullPlan()
    {
        var s = _settings.Current;
        return new List<TestPlanItem>
        {
            new(TestKind.CpuSingleThread, "CPU single-thread", new() { ["duration_s"] = "8", ["repetitions"] = "3" }, true),
            new(TestKind.CpuMultiThread, "CPU multi-thread", new() { ["duration_s"] = s.DefaultCpuDurationS.ToString(), ["repetitions"] = s.DefaultCpuRepetitions.ToString() }, true),
            new(TestKind.GpuRender, "GPU 3D render", new() { ["preset"] = s.GpuPreset, ["width"] = s.GpuWidth.ToString(), ["height"] = s.GpuHeight.ToString(), ["duration_s"] = s.GpuDurationS.ToString() }, false),
            new(TestKind.MemoryBandwidth, "Memory bandwidth", new() { ["size_mb"] = s.MemoryTestSizeMb.ToString(), ["reserve_mb"] = s.MemoryReserveMb.ToString() }, true),
            new(TestKind.MemoryIntegrity, "Memory integrity", new() { ["size_mb"] = Math.Min(512, s.MemoryTestSizeMb).ToString(), ["passes"] = "1", ["reserve_mb"] = s.MemoryReserveMb.ToString() }, true),
            new(TestKind.StorageSequentialRead, "Storage sequential read", new() { ["size_mb"] = s.StorageTestSizeMb.ToString() }, true),
            new(TestKind.StorageRandomRead, "Storage random read", new() { ["size_mb"] = Math.Min(256, s.StorageTestSizeMb).ToString() }, true),
            new(TestKind.CoolingCheck, "Cooling check (CPU)", new() { ["target"] = "cpu", ["load_s"] = "90", ["idle_s"] = "15", ["cooldown_s"] = "45" }, false),
        };
    }

    public async Task<DiagnosticSession> RunAsync(
        string name, TestKind sessionKind, IReadOnlyList<TestPlanItem> plan,
        IProgress<OrchestratorProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        progress.Report(new OrchestratorProgress(0, "Collecting hardware info", ""));
        var machine = await _hardware.BuildSnapshotAsync(ct);
        machine = machine with { Sensors = _sensors.Sensors.Select(Snapshot).ToList() };

        var results = new List<TestResultBase>();
        var alerts = new List<AppAlert>();
        using var safety = new SafetyMonitor(_sensors, _logFactory.CreateLogger<SafetyMonitor>());

        for (var i = 0; i < plan.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var item = plan[i];
            var frac = (double)i / plan.Count;
            progress.Report(new OrchestratorProgress(frac, item.DisplayName, $"Step {i + 1}/{plan.Count}"));

            var benchmark = CreateBenchmark(item.Kind);
            if (benchmark is null)
            {
                results.Add(Blocked(item, "Not implemented for this configuration."));
                continue;
            }
            var context = new BenchmarkContext
            {
                Machine = machine, Sensors = _sensors, Safety = safety,
                WorkingDirectory = Infrastructure.Storage.AppPaths.TempDirectory,
                Options = item.Options,
                IsAdministrator = machine.System.IsAdministrator,
            };

            // Arm light safety for load-bearing tests.
            var needsSafety = item.Kind is TestKind.CoolingCheck or TestKind.StressCpu
                or TestKind.StressGpu or TestKind.StressMemory or TestKind.StressCombined;
            SafetyLimits? limits = null;
            if (needsSafety)
            {
                limits = SafetyLimitBuilder.Build(machine, TimeSpan.FromMinutes(30),
                    item.Kind is TestKind.StressGpu or TestKind.StressCombined,
                    _settings.Current.CustomCpuTempLimitC, _settings.Current.CustomGpuTempLimitC);
                if (limits is null)
                {
                    results.Add(Blocked(item, "No safe thermal limits could be established; test blocked."));
                    continue;
                }
                safety.Arm(limits);
            }

            TestResultBase result;
            try
            {
                var itemProgress = new Progress<BenchmarkProgress>(p =>
                    progress.Report(new OrchestratorProgress(frac + p.Fraction / plan.Count, item.DisplayName, p.Phase)));
                if (item.UseWorker && _settings.Current.UseWorkerProcess && _worker.IsWorkerAvailable
                    && IsWorkerKind(item.Kind))
                {
                    result = await _worker.RunInWorkerAsync(item.Kind, item.Options, needsSafety ? safety : null, itemProgress, ct);
                    // Attach live timeline sampled by the host (worker has no sensors).
                    result = AttachHostTimeline(result);
                }
                else
                {
                    var runner = new BenchmarkRunner(_logFactory.CreateLogger<BenchmarkRunner>());
                    result = await runner.ExecuteAsync(benchmark, context, itemProgress, ct);
                }
            }
            catch (TestCancelledException)
            {
                result = Cancelled(item);
                results.Add(result);
                break;
            }
            catch (SafetyStopException ex)
            {
                result = SafetyStopped(item, ex);
                results.Add(result);
                alerts.Add(new AppAlert
                {
                    Severity = Severity.Error, Component = ComponentType.System,
                    Title = "Safety stop", Message = ex.Message,
                });
                break; // stop the whole session after a safety stop
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Test {Name} failed", item.DisplayName);
                result = Failed(item, ex);
            }
            finally
            {
                if (needsSafety)
                    try { safety.Disarm(); } catch { /* Best-effort cleanup path: must never throw. */ }
            }
            results.Add(result);

            // Persist incrementally: each stage survives later failures.
            try
            {
                var partial = BuildSession(name, sessionKind, started, machine, results, alerts, TestStatus.Running);
                await _store.SaveAsync(partial, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Incremental save failed");
            }
        }

        var finished = DateTimeOffset.UtcNow;
        var status = results.Any(r => r.Status == TestStatus.Cancelled) ? TestStatus.Cancelled
            : results.Any(r => r.Status is TestStatus.Failed or TestStatus.SafetyStopped) ? TestStatus.CompletedWithWarnings
            : TestStatus.Completed;
        var session = BuildSession(name, sessionKind, started, machine, results, alerts, status) with
        {
            FinishedAtUtc = finished,
            Duration = finished - started,
        };
        var scores = _scoring.ScoreSession(session, _settings.Current.ScoreWeights);
        var recs = _recommendations.Analyze(session with { Scores = scores });
        session = session with { Scores = scores, Recommendations = recs };
        await _store.SaveAsync(session, CancellationToken.None);

        foreach (var rec in recs.Where(r => r.Severity >= Severity.Warning).Take(10))
            _notifications.Push(new AppAlert
            {
                Severity = rec.Severity, Component = rec.Component,
                Title = rec.Title, Message = rec.ObservedValue,
            });

        progress.Report(new OrchestratorProgress(1, "Done", ""));
        return session;
    }

    private DiagnosticSession BuildSession(string name, TestKind kind, DateTimeOffset started,
        MachineSnapshot machine, List<TestResultBase> results, List<AppAlert> alerts, TestStatus status)
        => new()
        {
            Name = name, SessionKind = kind, StartedAtUtc = started, Status = status,
            AppVersion = AppVersion, ScoringVersion = AppConstants.ScoringVersion,
            Machine = machine, Results = results.ToList(), Alerts = alerts.ToList(),
        };

    internal static bool IsWorkerKind(TestKind kind) => kind is
        TestKind.CpuSingleThread or TestKind.CpuMultiThread or TestKind.CpuInteger
        or TestKind.CpuFloatingPoint or TestKind.CpuArray or TestKind.CpuMatrix
        or TestKind.MemoryBandwidth or TestKind.MemoryLatency or TestKind.MemoryIntegrity
        or TestKind.StorageSequentialRead or TestKind.StorageSequentialWrite
        or TestKind.StorageRandomRead or TestKind.StorageRandomWrite or TestKind.StorageLatency
        or TestKind.StressCpu or TestKind.StressMemory;

    private static string AppVersion
        => System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "1.0.0";

    private IBenchmark? CreateBenchmark(TestKind kind) => kind switch
    {
        TestKind.CpuSingleThread or TestKind.CpuMultiThread or TestKind.CpuInteger
        or TestKind.CpuFloatingPoint or TestKind.CpuArray or TestKind.CpuMatrix or TestKind.CpuStability
            => new CpuBenchmark(_logFactory.CreateLogger<CpuBenchmark>(), kind),
        TestKind.GpuRender => new GpuBenchmark(_logFactory.CreateLogger<GpuBenchmark>()),
        TestKind.MemoryBandwidth or TestKind.MemoryLatency or TestKind.MemoryIntegrity
            => new MemoryBenchmark(_logFactory.CreateLogger<MemoryBenchmark>(), kind),
        TestKind.StorageSequentialRead or TestKind.StorageSequentialWrite or TestKind.StorageRandomRead
        or TestKind.StorageRandomWrite or TestKind.StorageLatency
            => new StorageBenchmark(_logFactory.CreateLogger<StorageBenchmark>(), kind),
        TestKind.CoolingCheck => new CoolingCheck(_logFactory.CreateLogger<CoolingCheck>()),
        TestKind.StressCpu or TestKind.StressGpu or TestKind.StressMemory or TestKind.StressCombined
            => new StressBenchmark(_logFactory.CreateLogger<StressBenchmark>(), kind),
        _ => null,
    };

    private TestResultBase AttachHostTimeline(TestResultBase result)
    {
        // Host-side timeline for worker runs: sample current extremes once.
        var cpu = _sensors.FindByKind(Core.Enums.SensorKind.Temperature, ComponentType.Cpu)
            .Where(s => s.Value.HasValue).Select(s => s.Value!.Value).DefaultIfEmpty().Max();
        return result switch
        {
            CpuTestResult c => c with { MaxCpuTempC = c.MaxCpuTempC ?? cpu },
            MemoryTestResult m => m with { MaxCpuTempC = m.MaxCpuTempC ?? cpu },
            StorageTestResult s => s,
            StressTestResult st => st with { MaxCpuTempC = st.MaxCpuTempC ?? cpu },
            _ => result,
        };
    }

    private static SensorSnapshot Snapshot(SensorReading s) => new()
    {
        Id = s.Descriptor.Id, Name = s.Descriptor.Name, Component = s.Descriptor.Component,
        ComponentName = s.Descriptor.ComponentName, Kind = s.Descriptor.Kind, Unit = s.Descriptor.Unit,
        Source = s.Descriptor.Source, Value = s.Value, Min = s.Min, Max = s.Max, Average = s.Average,
        Availability = s.Availability, TimestampUtc = s.LastUpdateUtc,
    };

    private static TestResultBase Blocked(TestPlanItem item, string reason) => new CpuTestResult
    {
        Kind = item.Kind, Name = item.DisplayName, Status = TestStatus.Blocked,
        StartedAtUtc = DateTimeOffset.UtcNow, FinishedAtUtc = DateTimeOffset.UtcNow, ErrorMessage = reason,
    };
    private static TestResultBase Cancelled(TestPlanItem item) => new CpuTestResult
    {
        Kind = item.Kind, Name = item.DisplayName, Status = TestStatus.Cancelled,
        StartedAtUtc = DateTimeOffset.UtcNow, FinishedAtUtc = DateTimeOffset.UtcNow,
    };
    private static TestResultBase SafetyStopped(TestPlanItem item, SafetyStopException ex) => new CpuTestResult
    {
        Kind = item.Kind, Name = item.DisplayName, Status = TestStatus.SafetyStopped,
        StartedAtUtc = DateTimeOffset.UtcNow, FinishedAtUtc = DateTimeOffset.UtcNow, ErrorMessage = ex.Message,
    };
    private static TestResultBase Failed(TestPlanItem item, Exception ex) => new CpuTestResult
    {
        Kind = item.Kind, Name = item.DisplayName, Status = TestStatus.Failed,
        StartedAtUtc = DateTimeOffset.UtcNow, FinishedAtUtc = DateTimeOffset.UtcNow,
        ErrorMessage = ex.Message, TechnicalDetails = ex.ToString(),
    };
}

public sealed record OrchestratorProgress(double Fraction, string Phase, string Detail);
