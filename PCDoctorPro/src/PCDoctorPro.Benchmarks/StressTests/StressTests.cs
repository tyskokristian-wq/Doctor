using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Benchmarks.CPU;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Exceptions;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.StressTests;

/// <summary>
/// Controlled stress tests with gradual ramp-up, duty-cycled load levels,
/// and mandatory SafetyMonitor integration.
/// </summary>
public sealed class StressBenchmark : IBenchmark
{
    private readonly ILogger<StressBenchmark> _log;
    private readonly TestKind _kind;

    public StressBenchmark(ILogger<StressBenchmark> log, TestKind kind = TestKind.StressCpu)
    {
        _log = log;
        _kind = kind;
    }

    public TestKind Kind => _kind;
    public string Name => _kind switch
    {
        TestKind.StressGpu => "GPU stress",
        TestKind.StressMemory => "Memory stress",
        TestKind.StressCombined => "Combined stress (CPU+GPU)",
        _ => "CPU stress",
    };
    public string AlgorithmVersion => AlgorithmVersions.StressV1;
    public string Description => "Controlled sustained load with ramp-up, safety limits and emergency stop.";
    public bool RequiresAdmin => false;
    public bool IsDestructive => false;
    public bool RequiresUserConfirmation => true;

    public Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct)
    {
        if (context.Safety is null)
            return Task.FromResult(BenchmarkCapability.Blocked("Stress tests require an armed SafetyMonitor."));
        if (context.Safety is Safety.SafetyMonitor sm && !sm.IsArmed)
            return Task.FromResult(BenchmarkCapability.Blocked("SafetyMonitor is not armed."));
        var cpuTemps = context.Sensors?.FindByKind(SensorKind.Temperature, ComponentType.Cpu)
            .Where(s => s.Value.HasValue && s.Availability == DataAvailability.Available).ToList();
        if (cpuTemps is null or { Count: 0 })
            return Task.FromResult(BenchmarkCapability.Blocked(
                "CPU temperature sensor is required for stress tests and is unavailable."));
        var idle = cpuTemps.Max(s => s.Value!.Value);
        if (idle > 75)
            return Task.FromResult(BenchmarkCapability.Blocked(
                $"Idle CPU temperature is already {idle:F1} °C. Let the system cool down first."));
        return Task.FromResult(BenchmarkCapability.Ok($"Idle CPU temperature {idle:F1} °C — OK."));
    }

    public async Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        using var timeline = new TimelineCollector(context.Sensors, TimeSpan.FromSeconds(1));

        var minutes = context.GetOptionDouble("duration_min", 5);
        minutes = Math.Clamp(minutes, 1, 60);
        var loadPct = context.GetOptionInt("load_pct", 100);
        loadPct = loadPct switch { 25 or 50 or 75 or 100 => loadPct, _ => 100 };
        var duration = TimeSpan.FromMinutes(minutes);
        var ramp = TimeSpan.FromSeconds(Math.Min(60, duration.TotalSeconds * 0.15)); // gradual ramp-up

        var sw = Stopwatch.StartNew();
        long errors = 0;
        var stopReason = SafetyStopReason.None;
        if (context.Safety is not null)
            context.Safety.SafetyStopRequested += (_, e) => stopReason = e.Reason;

        try
        {
            if (_kind is TestKind.StressCpu or TestKind.StressCombined or TestKind.StressMemory)
            {
                await Task.Run(() => CpuLoad(duration, ramp, loadPct, _kind == TestKind.StressMemory,
                    v => errors += v, progress, sw, duration, ct), ct);
            }
            if (_kind is TestKind.StressGpu or TestKind.StressCombined)
            {
                // GPU load is driven by the GPU renderer when available; otherwise CPU-side
                // fallback is NOT a GPU test — report honestly.
                var gpuOk = await Gpu.GpuLoadDriver.TryRunAsync(context, duration, loadPct, progress, ct);
                if (!gpuOk)
                    throw new HardwareNotAvailableException(
                        "GPU load device is unavailable; GPU stress was not performed (no substitution with CPU load).");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && stopReason == SafetyStopReason.None)
        {
            throw new TestCancelledException();
        }
        sw.Stop();
        var finished = DateTimeOffset.UtcNow;
        var samples = timeline.Samples;
        var (throttling, evidence) = ThrottleAnalyzer.Analyze(samples, context.Machine.Cpu.TjMaxCelsius, null);

        var status = stopReason != SafetyStopReason.None ? TestStatus.SafetyStopped
            : errors > 0 ? TestStatus.CompletedWithWarnings : TestStatus.Completed;
        return new StressTestResult
        {
            Kind = _kind, Name = Name, AlgorithmVersion = AlgorithmVersion,
            Status = status, StartedAtUtc = started, FinishedAtUtc = finished,
            Duration = finished - started,
            SettingsSummary = $"duration={minutes:F0}min, load={loadPct}%",
            Warnings = errors > 0 ? new[] { $"{errors} compute verification error(s)." } : Array.Empty<string>(),
            Timeline = samples,
            MaxCpuTempC = samples.Where(s => s.CpuTempC.HasValue).Select(s => s.CpuTempC!.Value).DefaultIfEmpty().Max(),
            MaxGpuTempC = samples.Where(s => s.GpuTempC.HasValue).Select(s => s.GpuTempC!.Value).DefaultIfEmpty().Max(),
            ThrottleEvidence = evidence, ThrottlingDetected = throttling,
            Profile = Name, LoadPercent = loadPct, TargetDuration = duration,
            StopReason = stopReason, ComputeErrors = errors, LimitsVerified = true,
        };
    }

    /// <summary>Duty-cycled CPU burner. 100ms quanta: busy fraction = load%.</summary>
    internal static void CpuLoad(TimeSpan duration, TimeSpan ramp, int loadPct, bool memoryHeavy,
        Action<long> reportErrors, IProgress<BenchmarkProgress> progress,
        Stopwatch total, TimeSpan target, CancellationToken ct)
    {
        var threads = Environment.ProcessorCount;
        var end = DateTime.UtcNow + duration;
        var rampEnd = DateTime.UtcNow + ramp;
        var po = new ParallelOptions { MaxDegreeOfParallelism = threads };
        long errors = 0;

        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            // Ramp factor 0..1, then duty cycle for partial loads.
            var rampFactor = DateTime.UtcNow < rampEnd
                ? Math.Clamp((ramp.TotalMilliseconds - (rampEnd - DateTime.UtcNow).TotalMilliseconds) / Math.Max(1, ramp.TotalMilliseconds), 0.1, 1)
                : 1.0;
            var duty = loadPct / 100.0 * rampFactor;
            var busyMs = (int)(100 * duty);
            var idleMs = 100 - busyMs;

            Parallel.For(0, threads, po, t =>
            {
                var quantum = Stopwatch.StartNew();
                var seed = (ulong)(t * 0x85EBCA6B + Environment.TickCount);
                while (quantum.ElapsedMilliseconds < busyMs)
                {
                    if (memoryHeavy)
                    {
                        var buf = new int[1 << 16];
                        CpuKernels.InitArray(buf, (uint)seed);
                        var (_, c1) = CpuKernels.ArrayPass(buf, 2);
                        CpuKernels.InitArray(buf, (uint)seed);
                        var (_, c2) = CpuKernels.ArrayPass(buf, 2);
                        if (c1 != c2) Interlocked.Increment(ref errors);
                    }
                    else
                    {
                        var (_, c1) = CpuKernels.Integer(seed, 200_000);
                        var (_, c2) = CpuKernels.Integer(seed, 200_000);
                        if (c1 != c2) Interlocked.Increment(ref errors);
                    }
                    seed += 0x9E3779B9;
                }
            });
            if (idleMs > 0)
            {
                var idleSw = Stopwatch.StartNew();
                while (idleSw.ElapsedMilliseconds < idleMs)
                {
                    ct.ThrowIfCancellationRequested();
                    Thread.Sleep(5);
                }
            }
            var frac = Math.Clamp(total.Elapsed / target, 0, 1);
            progress.Report(new BenchmarkProgress
            {
                Fraction = frac, Phase = DateTime.UtcNow < rampEnd ? "Ramp-up" : "Sustained load",
                EstimatedRemaining = target - total.Elapsed,
            });
        }
        reportErrors(errors);
    }
}
