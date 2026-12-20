using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.CPU;

/// <summary>CPU benchmark suite: single/multi-thread, int/float/array/matrix + stability.</summary>
public sealed class CpuBenchmark : IBenchmark
{
    private readonly ILogger<CpuBenchmark> _log;
    private readonly TestKind _kind;

    public CpuBenchmark(ILogger<CpuBenchmark> log, TestKind kind = TestKind.CpuMultiThread)
    {
        _log = log;
        _kind = kind;
    }

    public TestKind Kind => _kind;
    public string Name => _kind switch
    {
        TestKind.CpuSingleThread => "CPU single-thread",
        TestKind.CpuInteger => "CPU integer",
        TestKind.CpuFloatingPoint => "CPU floating-point",
        TestKind.CpuArray => "CPU array processing",
        TestKind.CpuMatrix => "CPU matrix",
        TestKind.CpuStability => "CPU stability",
        _ => "CPU multi-thread",
    };
    public string AlgorithmVersion => AlgorithmVersions.CpuV1;
    public string Description => "Deterministic compute kernels with checksum verification, warm-up and repetitions.";
    public bool RequiresAdmin => false;
    public bool IsDestructive => false;
    public bool RequiresUserConfirmation => false;

    public Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct)
    {
        if (Environment.ProcessorCount < 1)
            return Task.FromResult(BenchmarkCapability.Blocked("No processors detected."));
        return Task.FromResult(BenchmarkCapability.Ok());
    }

    public async Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        using var timeline = new TimelineCollector(context.Sensors, TimeSpan.FromSeconds(1));

        var threads = _kind == TestKind.CpuSingleThread ? 1 : context.GetOptionInt("threads", Environment.ProcessorCount);
        threads = Math.Clamp(threads, 1, Environment.ProcessorCount * 2);
        var seconds = _kind == TestKind.CpuStability
            ? context.GetOptionDouble("duration_s", 120)
            : context.GetOptionDouble("duration_s", 10);
        seconds = Math.Clamp(seconds, 2, 3600);
        var repetitions = _kind == TestKind.CpuStability ? 1 : context.GetOptionInt("repetitions", 3);
        repetitions = Math.Clamp(repetitions, 1, 11);

        // Warm-up (not measured).
        progress.Report(new BenchmarkProgress { Fraction = 0.02, Phase = "Warm-up" });
        await Task.Run(() => RunKernel(_kind, 1, TimeSpan.FromSeconds(Math.Min(2, seconds)), ct), ct);

        // Cold measurement.
        var cold = await Task.Run(() => RunKernel(_kind, threads, TimeSpan.FromSeconds(seconds / Math.Max(1, repetitions)), ct), ct);
        var scores = new List<double> { cold.opsPerSecond };
        timeline.SetScoreProvider(() => scores.Count > 0 ? scores[^1] : null);
        ReportProgress(progress, 0.3, "Measuring", cold);

        // Repetitions.
        long mismatches = cold.checksumMismatches;
        for (var r = 1; r < repetitions; r++)
        {
            ct.ThrowIfCancellationRequested();
            var rep = await Task.Run(() => RunKernel(_kind, threads, TimeSpan.FromSeconds(seconds / repetitions), ct), ct);
            scores.Add(rep.opsPerSecond);
            mismatches += rep.checksumMismatches;
            ReportProgress(progress, 0.3 + 0.6 * r / repetitions, $"Repetition {r + 1}/{repetitions}", rep);
        }

        // Warm measurement (after sustained load) for warm-up loss.
        var warm = await Task.Run(() => RunKernel(_kind, threads, TimeSpan.FromSeconds(Math.Min(5, seconds)), ct), ct);
        var stats = Statistics.Describe(scores, "ops/s");
        var warmupLoss = cold.opsPerSecond > 0
            ? (cold.opsPerSecond - warm.opsPerSecond) / cold.opsPerSecond * 100.0 : 0;
        var stability = Statistics.StabilityFromCv(stats.CoefficientOfVariationPct);

        double? singleOps = null, multiOps = null, scaling = null;
        if (_kind == TestKind.CpuMultiThread)
        {
            multiOps = stats.Median;
            var single = await Task.Run(() => RunKernel(TestKind.CpuSingleThread, 1, TimeSpan.FromSeconds(3), ct), ct);
            singleOps = single.opsPerSecond;
            if (singleOps > 0)
                scaling = multiOps / (singleOps * threads) * 100.0;
        }
        else if (_kind == TestKind.CpuSingleThread)
        {
            singleOps = stats.Median;
        }

        if (mismatches > 0)
            warnings.Add($"{mismatches} checksum mismatch(es): computation results were not reproducible — possible instability.");

        var finished = DateTimeOffset.UtcNow;
        var samples = timeline.Samples;
        var (throttling, evidence) = ThrottleAnalyzer.Analyze(samples,
            context.Machine.Cpu.TjMaxCelsius, warmupLoss > 0 ? warmupLoss : null);

        progress.Report(new BenchmarkProgress { Fraction = 1, Phase = "Done" });
        return new CpuTestResult
        {
            Kind = _kind,
            Name = Name,
            AlgorithmVersion = AlgorithmVersion,
            Status = mismatches > 0 ? TestStatus.CompletedWithWarnings : TestStatus.Completed,
            StartedAtUtc = started,
            FinishedAtUtc = finished,
            Duration = finished - started,
            SettingsSummary = $"threads={threads}, duration={seconds:F0}s, reps={repetitions}",
            Warnings = warnings,
            Timeline = samples,
            MaxCpuTempC = samples.Where(s => s.CpuTempC.HasValue).Select(s => s.CpuTempC!.Value).DefaultIfEmpty().Max(),
            MaxGpuTempC = null,
            ThrottleEvidence = evidence,
            ThrottlingDetected = throttling,
            ScoreOpsPerSecond = stats.Median,
            SingleThreadOps = singleOps,
            MultiThreadOps = multiOps,
            ScalingEfficiencyPct = scaling,
            Repetitions = stats,
            WarmupLossPct = warmupLoss,
            StabilityPct = stability,
            ThreadsUsed = threads,
            IntegrityVerified = mismatches == 0,
            ChecksumMismatches = mismatches,
        };
    }

    private static void ReportProgress(IProgress<BenchmarkProgress> p, double f, string phase, (double opsPerSecond, long checksumMismatches) r)
        => p.Report(new BenchmarkProgress { Fraction = f, Phase = phase, Detail = $"{r.opsPerSecond / 1e6:F1} Mops/s" });

    /// <summary>Runs the kernel for at least the target duration across N threads; verifies checksums.</summary>
    internal static (double opsPerSecond, long checksumMismatches) RunKernel(
        TestKind kind, int threads, TimeSpan target, CancellationToken ct)
    {
        // Calibrate: single short pass to size the work.
        long totalOps = 0;
        long mismatches = 0;
        var sw = Stopwatch.StartNew();
        var po = new ParallelOptions { MaxDegreeOfParallelism = threads, CancellationToken = ct };
        try
        {
            Parallel.For(0, threads, po, t =>
            {
                var localOps = 0L;
                var seed = (ulong)(0x9E3779B9 + t * 0x85EBCA6B);
                // Reference checksums computed twice and compared (reproducibility).
                while (sw.Elapsed < target)
                {
                    ct.ThrowIfCancellationRequested();
                    switch (kind)
                    {
                        case TestKind.CpuInteger:
                        case TestKind.CpuSingleThread:
                        case TestKind.CpuMultiThread:
                        case TestKind.CpuStability:
                        {
                            var (o1, c1) = CpuKernels.Integer(seed, 2_000_000);
                            var (o2, c2) = CpuKernels.Integer(seed, 2_000_000);
                            if (c1 != c2) Interlocked.Increment(ref mismatches);
                            localOps += o1 + o2;
                            break;
                        }
                        case TestKind.CpuFloatingPoint:
                        {
                            var (o1, c1) = CpuKernels.FloatingPoint(seed, 500_000);
                            var (o2, c2) = CpuKernels.FloatingPoint(seed, 500_000);
                            if (c1 != c2) Interlocked.Increment(ref mismatches);
                            localOps += o1 + o2;
                            break;
                        }
                        case TestKind.CpuArray:
                        {
                            var buf = new int[1 << 20];
                            CpuKernels.InitArray(buf, (uint)seed);
                            var (o1, c1) = CpuKernels.ArrayPass(buf, 4);
                            CpuKernels.InitArray(buf, (uint)seed);
                            var (o2, c2) = CpuKernels.ArrayPass(buf, 4);
                            if (c1 != c2) Interlocked.Increment(ref mismatches);
                            localOps += o1 + o2;
                            break;
                        }
                        case TestKind.CpuMatrix:
                        {
                            const int n = 192;
                            var a = new float[n * n]; var b = new float[n * n]; var c = new float[n * n];
                            CpuKernels.InitMatrix(a, n, (uint)seed);
                            CpuKernels.InitMatrix(b, n, (uint)(seed + 1));
                            var (o1, c1) = CpuKernels.MatrixMultiply(a, b, c, n);
                            var (o2, c2) = CpuKernels.MatrixMultiply(a, b, c, n);
                            if (c1 != c2) Interlocked.Increment(ref mismatches);
                            localOps += o1 + o2;
                            break;
                        }
                    }
                    seed += 0xC2B2AE35;
                }
                Interlocked.Add(ref totalOps, localOps);
            });
        }
        catch (OperationCanceledException) { /* Expected on cancellation. */ }
        sw.Stop();
        var seconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        return (totalOps / seconds, mismatches);
    }
}
