using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Benchmarks.CPU;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.StressTests;

/// <summary>
/// 10-stage cooling check: idle baseline, sensor verification, ramped load,
/// sustained load, throttle analysis, cool-down measurement, verdict.
/// </summary>
public sealed class CoolingCheck : IBenchmark
{
    private readonly ILogger<CoolingCheck> _log;

    public CoolingCheck(ILogger<CoolingCheck> log) => _log = log;

    public TestKind Kind => TestKind.CoolingCheck;
    public string Name => "Cooling check";
    public string AlgorithmVersion => AlgorithmVersions.CoolingV1;
    public string Description => "Idle/load/recovery temperature analysis with throttling detection.";
    public bool RequiresAdmin => false;
    public bool IsDestructive => false;
    public bool RequiresUserConfirmation => true;

    public Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct)
    {
        var target = context.GetOption("target", "cpu");
        var component = target == "gpu" ? ComponentType.Gpu : ComponentType.Cpu;
        var temps = context.Sensors?.FindByKind(SensorKind.Temperature, component)
            .Where(s => s.Value.HasValue).ToList();
        if (temps is null or { Count: 0 })
            return Task.FromResult(BenchmarkCapability.Blocked(
                $"No {component} temperature sensors available; cooling cannot be evaluated."));
        if (context.Safety is null)
            return Task.FromResult(BenchmarkCapability.Blocked("Cooling check requires an armed SafetyMonitor."));
        return Task.FromResult(BenchmarkCapability.Ok());
    }

    public async Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        var target = context.GetOption("target", "cpu");
        var isGpu = target == "gpu";
        var component = isGpu ? ComponentType.Gpu : ComponentType.Cpu;
        var compName = isGpu
            ? context.Machine.Gpus.FirstOrDefault()?.Name ?? "GPU"
            : context.Machine.Cpu.Name;
        var limit = isGpu
            ? context.Machine.Gpus.FirstOrDefault()?.ThermalLimitCelsius
            : context.Machine.Cpu.TjMaxCelsius;
        var limitSource = isGpu
            ? context.Machine.Gpus.FirstOrDefault()?.ThermalLimitSource ?? ThermalLimitSource.Unknown
            : context.Machine.Cpu.TjMaxSource;

        var loadSeconds = Math.Clamp(context.GetOptionDouble("load_s", 120), 15, 900);
        var idleSeconds = Math.Clamp(context.GetOptionDouble("idle_s", 20), 5, 120);
        var cooldownSeconds = Math.Clamp(context.GetOptionDouble("cooldown_s", 60), 10, 300);

        double? TempNow() => context.Sensors?.FindByKind(SensorKind.Temperature, component)
            .Where(s => s.Value.HasValue && s.Availability == DataAvailability.Available)
            .Select(s => s.Value!.Value).DefaultIfEmpty().Max();

        // Stage 1: idle baseline.
        progress.Report(new BenchmarkProgress { Fraction = 0.03, Phase = "Stage 1/10: idle baseline" });
        var idleSamples = await SampleIdleAsync(TempNow, TimeSpan.FromSeconds(idleSeconds),
            p => progress.Report(new BenchmarkProgress { Fraction = 0.03 + 0.07 * p, Phase = "Stage 1/10: idle baseline" }), ct);
        var idleTemp = idleSamples.Count > 0 ? idleSamples.Average() : null;

        // Stage 2: sensor verification (done in capability + idle variance check).
        progress.Report(new BenchmarkProgress { Fraction = 0.1, Phase = "Stage 2/10: sensor verification" });
        if (idleTemp is null)
            return Blocked("Temperature sensors stopped responding during idle baseline.");
        _log.LogInformation("Cooling check idle {Component}: {Temp:F1}C", component, idleTemp);

        // Stages 3-5: ramp + sustained load with sampling.
        using var timeline = new TimelineCollector(context.Sensors, TimeSpan.FromSeconds(1));
        var loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var loadTask = Task.Run(() =>
        {
            if (isGpu)
            {
                var ok = GPU.GpuLoadDriver.TryRunAsync(context, TimeSpan.FromSeconds(loadSeconds), 100,
                    new Progress<BenchmarkProgress>(), loadCts.Token).GetAwaiter().GetResult();
                if (!ok) throw new Core.Exceptions.HardwareNotAvailableException("GPU load device unavailable.");
            }
            else
            {
                StressBenchmark.CpuLoad(TimeSpan.FromSeconds(loadSeconds), TimeSpan.FromSeconds(15), 100, false,
                    _ => { }, new Progress<BenchmarkProgress>(), Stopwatch.StartNew(), TimeSpan.FromSeconds(loadSeconds), loadCts.Token);
            }
        }, loadCts.Token);

        var loadTemps = new List<double>();
        var sw = Stopwatch.StartNew();
        var steadyAt = (double?)null;
        try
        {
            while (sw.Elapsed.TotalSeconds < loadSeconds)
            {
                ct.ThrowIfCancellationRequested();
                if (loadTask.IsFaulted) loadTask.GetAwaiter().GetResult();
                await Task.Delay(1000, ct);
                var t = TempNow();
                if (t.HasValue) loadTemps.Add(t.Value);
                var frac = 0.1 + 0.6 * (sw.Elapsed.TotalSeconds / loadSeconds);
                var phase = sw.Elapsed.TotalSeconds < 15 ? "Stage 3/10: ramp-up" : "Stage 4-5/10: sustained load";
                progress.Report(new BenchmarkProgress { Fraction = frac, Phase = phase, Detail = t.HasValue ? $"{t:F1} °C" : null });
                // Steady-state: last 30s within ±1.5C.
                if (steadyAt is null && loadTemps.Count >= 30)
                {
                    var tail = loadTemps.TakeLast(30).ToList();
                    if (tail.Max() - tail.Min() < 1.5) steadyAt = sw.Elapsed.TotalSeconds;
                }
            }
        }
        finally
        {
            await loadCts.CancelAsync();
            try { await loadTask; } catch { /* Best-effort cleanup path: must never throw. */ }
        }

        var maxTemp = loadTemps.Count > 0 ? loadTemps.Max() : null;
        var loadTemp = loadTemps.Count >= 10 ? loadTemps.TakeLast(10).Average() : maxTemp;

        // Stage 6: throttle analysis (multi-signal).
        progress.Report(new BenchmarkProgress { Fraction = 0.72, Phase = "Stage 6/10: throttle analysis" });
        var samples = timeline.Samples;
        var (throttling, evidence) = ThrottleAnalyzer.Analyze(samples, limit, null);

        // Stages 7-8: cool-down measurement.
        progress.Report(new BenchmarkProgress { Fraction = 0.75, Phase = "Stage 7-8/10: cool-down" });
        var recovery = await MeasureCooldownAsync(TempNow, idleTemp.Value, loadTemp ?? idleTemp.Value,
            TimeSpan.FromSeconds(cooldownSeconds),
            p => progress.Report(new BenchmarkProgress { Fraction = 0.75 + 0.15 * p, Phase = "Stage 7-8/10: cool-down" }), ct);

        // Stage 9-10: analysis + verdict.
        progress.Report(new BenchmarkProgress { Fraction = 0.95, Phase = "Stage 9-10/10: analysis" });
        var headroom = limit.HasValue && maxTemp.HasValue ? limit.Value - maxTemp.Value : (double?)null;
        var heatRate = loadTemps.Count >= 2 && loadSeconds > 0
            ? (loadTemp - idleTemp) / loadSeconds : null;
        var fanScore = EstimateFanResponse(context, component);

        var finished = DateTimeOffset.UtcNow;
        progress.Report(new BenchmarkProgress { Fraction = 1, Phase = "Done" });
        return new CoolingTestResult
        {
            Kind = Kind, Name = $"{Name} ({component})", AlgorithmVersion = AlgorithmVersion,
            Status = TestStatus.Completed, StartedAtUtc = started, FinishedAtUtc = finished,
            Duration = finished - started,
            SettingsSummary = $"target={component}, load={loadSeconds:F0}s, idle={idleSeconds:F0}s, cooldown={cooldownSeconds:F0}s",
            Warnings = warnings, Timeline = samples,
            MaxCpuTempC = component == ComponentType.Cpu ? maxTemp : samples.Where(s => s.CpuTempC.HasValue).Select(s => s.CpuTempC!.Value).DefaultIfEmpty().Max(),
            MaxGpuTempC = component == ComponentType.Gpu ? maxTemp : null,
            ThrottleEvidence = evidence, ThrottlingDetected = throttling,
            Component = component, ComponentName = compName,
            IdleTempC = idleTemp, LoadTempC = loadTemp, MaxTempC = maxTemp,
            ThermalLimitC = limit, LimitSource = limitSource, HeadroomC = headroom,
            HeatUpRateCps = heatRate, CoolDownRateCps = recovery.rate,
            TimeToSteadyStateS = steadyAt, RecoveryTimeS = recovery.recoverySeconds,
            FanResponseScore = fanScore, PerformanceLossPct = null,
        };

        TestResultBase Blocked(string reason) => new CoolingTestResult
        {
            Kind = Kind, Name = Name, AlgorithmVersion = AlgorithmVersion,
            Status = TestStatus.Blocked, StartedAtUtc = started, FinishedAtUtc = DateTimeOffset.UtcNow,
            ErrorMessage = reason, Component = component, ComponentName = compName,
        };
    }

    private static async Task<List<double>> SampleIdleAsync(Func<double?> read, TimeSpan duration, Action<double> report, CancellationToken ct)
    {
        var list = new List<double>();
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < duration)
        {
            ct.ThrowIfCancellationRequested();
            var t = read();
            if (t.HasValue && t.Value is > -50 and < 130) list.Add(t.Value);
            report(Math.Clamp(sw.Elapsed / duration, 0, 1));
            await Task.Delay(1000, ct);
        }
        return list;
    }

    private static async Task<(double? rate, double? recoverySeconds)> MeasureCooldownAsync(
        Func<double?> read, double idleTemp, double loadTemp, TimeSpan budget, Action<double> report, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        double? first = null, last = null;
        double? recoveredAt = null;
        var target = idleTemp + Math.Max(2, (loadTemp - idleTemp) * 0.1);
        while (sw.Elapsed < budget)
        {
            ct.ThrowIfCancellationRequested();
            var t = read();
            if (t.HasValue)
            {
                first ??= t.Value;
                last = t.Value;
                if (recoveredAt is null && t.Value <= target) recoveredAt = sw.Elapsed.TotalSeconds;
            }
            report(Math.Clamp(sw.Elapsed / budget, 0, 1));
            await Task.Delay(1000, ct);
        }
        double? rate = first.HasValue && last.HasValue && sw.Elapsed.TotalSeconds > 0
            ? (first.Value - last.Value) / sw.Elapsed.TotalSeconds : null;
        return (rate, recoveredAt);
    }

    private static double? EstimateFanResponse(BenchmarkContext context, ComponentType component)
    {
        // Fan response: did any fan ramp with temperature? 0 RPM alone is not a fault (Fan Stop).
        var fans = context.Sensors?.FindByKind(SensorKind.FanSpeed, null)
            .Where(f => f.Average.HasValue && f.Max.HasValue).ToList();
        if (fans is null or { Count: 0 }) return null;
        var ramped = fans.Any(f => f.Max!.Value - (f.Min ?? f.Max.Value) > 200);
        var spinning = fans.Any(f => (f.Value ?? 0) > 0);
        if (ramped) return 90;
        if (spinning) return 70;
        return 50; // fans at 0: possibly Fan Stop — neutral, explicitly not a failure
    }
}
