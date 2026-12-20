using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Exceptions;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.Common;

/// <summary>Orchestrates benchmark execution: capability check, timeline sampling, safety integration.</summary>
public sealed class BenchmarkRunner
{
    private readonly ILogger<BenchmarkRunner> _log;

    public BenchmarkRunner(ILogger<BenchmarkRunner> log) => _log = log;

    public async Task<TestResultBase> ExecuteAsync(
        IBenchmark benchmark,
        BenchmarkContext context,
        IProgress<BenchmarkProgress> progress,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        _log.LogInformation("Starting benchmark {Name} ({Kind})", benchmark.Name, benchmark.Kind);
        var capability = await benchmark.CheckCapabilityAsync(context, ct);
        if (!capability.CanRun)
        {
            _log.LogWarning("Benchmark {Name} blocked: {Reason}", benchmark.Name, capability.Reason);
            return BlockedResult(benchmark, capability.Reason);
        }
        foreach (var w in capability.Warnings)
            _log.LogWarning("Benchmark {Name} warning: {Warning}", benchmark.Name, w);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (context.Safety is not null)
        {
            context.Safety.SafetyStopRequested += OnSafetyStop;
            void OnSafetyStop(object? s, SafetyStopEventArgs e)
            {
                _log.LogError("Safety stop during {Name}: {Reason} {Details}", benchmark.Name, e.Reason, e.Details);
                linked.Cancel();
            }
            try
            {
                return await benchmark.RunAsync(context, progress, linked.Token);
            }
            catch (OperationCanceledException) when (context.Safety.StopReason != SafetyStopReason.None)
            {
                throw new SafetyStopException(context.Safety.StopReason,
                    $"Safety stop ({context.Safety.StopReason}): {context.Safety.StopDetails}");
            }
            finally
            {
                context.Safety.SafetyStopRequested -= OnSafetyStop;
            }
        }
        try
        {
            return await benchmark.RunAsync(context, progress, linked.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new TestCancelledException();
        }
        finally
        {
            sw.Stop();
            _log.LogInformation("Benchmark {Name} finished in {Elapsed}", benchmark.Name, sw.Elapsed);
        }
    }

    private static TestResultBase BlockedResult(IBenchmark benchmark, string reason)
        => new CpuTestResult
        {
            Kind = benchmark.Kind,
            Name = benchmark.Name,
            AlgorithmVersion = benchmark.AlgorithmVersion,
            Status = TestStatus.Blocked,
            StartedAtUtc = DateTimeOffset.UtcNow,
            FinishedAtUtc = DateTimeOffset.UtcNow,
            ErrorMessage = reason,
        };
}

/// <summary>Collects periodic stability samples during a test.</summary>
public sealed class TimelineCollector : IDisposable
{
    private readonly ISensorService? _sensors;
    private readonly List<StabilitySample> _samples = new();
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    private readonly PeriodicTimer _timer;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private Func<double?>? _scoreProvider;

    public TimelineCollector(ISensorService? sensors, TimeSpan interval)
    {
        _sensors = sensors;
        _timer = new PeriodicTimer(interval);
        _loop = Task.Run(LoopAsync);
    }

    public void SetScoreProvider(Func<double?> provider) => _scoreProvider = provider;

    public IReadOnlyList<StabilitySample> Samples
    {
        get { lock (_samples) return _samples.ToList(); }
    }

    private async Task LoopAsync()
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(_cts.Token))
            {
                var s = Sample();
                lock (_samples)
                {
                    _samples.Add(s);
                    if (_samples.Count > 7200) _samples.RemoveRange(0, _samples.Count - 7200);
                }
            }
        }
        catch (OperationCanceledException) { /* Expected on cancellation. */ }
    }

    private StabilitySample Sample()
    {
        double? First(SensorKind k, ComponentType c)
            => _sensors?.FindByKind(k, c).FirstOrDefault(x => x.Value.HasValue)?.Value;
        double? Max(SensorKind k, ComponentType c)
        {
            var vals = _sensors?.FindByKind(k, c).Where(x => x.Value.HasValue).Select(x => x.Value!.Value).ToList();
            return vals is { Count: > 0 } ? vals.Max() : null;
        }
        return new StabilitySample
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            ElapsedSeconds = _sw.Elapsed.TotalSeconds,
            CpuTempC = Max(SensorKind.Temperature, ComponentType.Cpu),
            GpuTempC = Max(SensorKind.Temperature, ComponentType.Gpu),
            CpuClockMhz = Max(SensorKind.Clock, ComponentType.Cpu),
            GpuClockMhz = Max(SensorKind.Clock, ComponentType.Gpu),
            CpuLoadPct = First(SensorKind.Load, ComponentType.Cpu),
            GpuLoadPct = First(SensorKind.Load, ComponentType.Gpu),
            CpuPowerW = First(SensorKind.Power, ComponentType.Cpu),
            GpuPowerW = First(SensorKind.Power, ComponentType.Gpu),
            Score = _scoreProvider?.Invoke(),
        };
    }

    public void Dispose()
    {
        _cts.Cancel();
        _timer.Dispose();
        try { _loop.GetAwaiter().GetResult(); } catch { /* Best-effort cleanup path: must never throw. */ }
        _cts.Dispose();
    }
}

public static class ThrottleAnalyzer
{
    /// <summary>
    /// Multi-signal throttling analysis. Frequency drop alone is NOT enough:
    /// it must coincide with heat, power limits, or measured performance loss.
    /// </summary>
    public static (bool throttling, ThrottleEvidence evidence) Analyze(
        IReadOnlyList<StabilitySample> timeline,
        double? thermalLimitC,
        double? warmupLossPct)
    {
        var evidence = ThrottleEvidence.None;
        if (timeline.Count < 4) return (false, evidence);

        var first = timeline.Take(timeline.Count / 3).ToList();
        var last = timeline.Skip(timeline.Count * 2 / 3).ToList();
        double? Avg(IEnumerable<StabilitySample> xs, Func<StabilitySample, double?> sel)
        {
            var v = xs.Select(sel).Where(x => x.HasValue).Select(x => x!.Value).ToList();
            return v.Count == 0 ? null : v.Average();
        }

        var tFirst = Avg(first, s => s.CpuTempC) ?? Avg(first, s => s.GpuTempC);
        var tLast = Avg(last, s => s.CpuTempC) ?? Avg(last, s => s.GpuTempC);
        var cFirst = Avg(first, s => s.CpuClockMhz) ?? Avg(first, s => s.GpuClockMhz);
        var cLast = Avg(last, s => s.CpuClockMhz) ?? Avg(last, s => s.GpuClockMhz);

        if (tLast.HasValue && thermalLimitC.HasValue && thermalLimitC.Value - tLast.Value < 5)
            evidence |= ThrottleEvidence.HighTemperature;
        if (cFirst.HasValue && cLast.HasValue && cFirst.Value > 0
            && (cFirst.Value - cLast.Value) / cFirst.Value > 0.08)
            evidence |= ThrottleEvidence.FrequencyDropUnderLoad;
        if (warmupLossPct is > 12)
            evidence |= ThrottleEvidence.PerformanceDropAfterWarmup;

        // Clock instability: high variance in the last third.
        var clocks = last.Select(s => s.CpuClockMhz ?? s.GpuClockMhz).Where(x => x.HasValue).Select(x => x!.Value).ToList();
        if (clocks.Count >= 4)
        {
            var mean = clocks.Average();
            var cv = mean > 0 ? Math.Sqrt(clocks.Average(v => (v - mean) * (v - mean))) / mean : 0;
            if (cv > 0.08) evidence |= ThrottleEvidence.ClockUnstable;
        }

        var throttling = evidence.HasFlag(ThrottleEvidence.HighTemperature)
            && (evidence.HasFlag(ThrottleEvidence.FrequencyDropUnderLoad)
                || evidence.HasFlag(ThrottleEvidence.PerformanceDropAfterWarmup)
                || evidence.HasFlag(ThrottleEvidence.HardwareThrottleFlag));
        return (throttling, evidence);
    }
}
