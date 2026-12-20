using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.Memory;

/// <summary>
/// Memory bandwidth / latency / integrity tests. Uses only process-allocated
/// memory, keeps a safety reserve for Windows, and never claims full-RAM coverage.
/// </summary>
public sealed class MemoryBenchmark : IBenchmark
{
    private readonly ILogger<MemoryBenchmark> _log;
    private readonly TestKind _kind;

    public MemoryBenchmark(ILogger<MemoryBenchmark> log, TestKind kind = TestKind.MemoryBandwidth)
    {
        _log = log;
        _kind = kind;
    }

    public TestKind Kind => _kind;
    public string Name => _kind switch
    {
        TestKind.MemoryLatency => "Memory latency",
        TestKind.MemoryIntegrity => "Memory integrity",
        _ => "Memory bandwidth",
    };
    public string AlgorithmVersion => AlgorithmVersions.MemoryV1;
    public string Description => "Bandwidth (read/write/copy), access latency and pattern-based integrity of allocated memory.";
    public bool RequiresAdmin => false;
    public bool IsDestructive => false;
    public bool RequiresUserConfirmation => false;

    public Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct)
    {
        var avail = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (avail < 256L * 1024 * 1024)
            return Task.FromResult(BenchmarkCapability.Blocked("Not enough available memory to run a safe memory test."));
        return Task.FromResult(BenchmarkCapability.Ok());
    }

    public async Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        using var timeline = new TimelineCollector(context.Sensors, TimeSpan.FromSeconds(1));

        var requestedMb = context.GetOptionInt("size_mb", 512);
        var maxFraction = context.GetOptionDouble("max_fraction", 0.5);
        var reserveMb = context.GetOptionInt("reserve_mb", 2048);
        var passes = context.GetOptionInt("passes", _kind == TestKind.MemoryIntegrity ? 2 : 1);
        passes = Math.Clamp(passes, 1, 5);

        var gcInfo = GC.GetGCMemoryInfo();
        var availBytes = (long)gcInfo.TotalAvailableMemoryBytes;
        var maxByFraction = (long)(availBytes * Math.Clamp(maxFraction, 0.05, 0.75));
        var maxByReserve = availBytes - (long)reserveMb * 1024 * 1024;
        var budget = Math.Min(maxByFraction, maxByReserve);
        var sizeBytes = Math.Min((long)requestedMb * 1024 * 1024, budget);
        sizeBytes = Math.Max(sizeBytes, 64L * 1024 * 1024);
        if (sizeBytes < (long)requestedMb * 1024 * 1024)
            warnings.Add($"Test size reduced to {sizeBytes / 1024 / 1024} MB to keep a safe memory reserve.");

        double? read = null, write = null, copy = null, latency = null;
        long errors = 0;
        ulong tested = (ulong)sizeBytes;

        if (_kind is TestKind.MemoryBandwidth or TestKind.MemoryIntegrity)
        {
            progress.Report(new BenchmarkProgress { Fraction = 0.1, Phase = "Read test" });
            read = await Task.Run(() => MeasureRead(sizeBytes, ct), ct);
            progress.Report(new BenchmarkProgress { Fraction = 0.35, Phase = "Write test" });
            write = await Task.Run(() => MeasureWrite(sizeBytes, ct), ct);
            progress.Report(new BenchmarkProgress { Fraction = 0.6, Phase = "Copy test" });
            copy = await Task.Run(() => MeasureCopy(sizeBytes, ct), ct);
        }
        if (_kind is TestKind.MemoryLatency or TestKind.MemoryBandwidth or TestKind.MemoryIntegrity)
        {
            progress.Report(new BenchmarkProgress { Fraction = 0.75, Phase = "Latency test" });
            latency = await Task.Run(() => MeasureLatency(ct), ct);
        }
        if (_kind == TestKind.MemoryIntegrity)
        {
            progress.Report(new BenchmarkProgress { Fraction = 0.85, Phase = "Pattern verification" });
            errors = await Task.Run(() => VerifyPatterns(sizeBytes, passes, ct), ct);
            if (errors > 0) warnings.Add($"{errors} pattern verification error(s) in the allocated test region.");
        }

        var finished = DateTimeOffset.UtcNow;
        var samples = timeline.Samples;
        var status = errors > 0 ? TestStatus.CompletedWithWarnings : TestStatus.Completed;
        progress.Report(new BenchmarkProgress { Fraction = 1, Phase = "Done" });
        return new MemoryTestResult
        {
            Kind = _kind, Name = Name, AlgorithmVersion = AlgorithmVersion,
            Status = status, StartedAtUtc = started, FinishedAtUtc = finished,
            Duration = finished - started,
            SettingsSummary = $"size={sizeBytes / 1024 / 1024}MB, passes={passes}",
            Warnings = warnings, Timeline = samples,
            ReadMBps = read, WriteMBps = write, CopyMBps = copy, LatencyNs = latency,
            BytesTested = tested, Passes = passes, Errors = errors,
            IntegrityVerified = _kind == TestKind.MemoryIntegrity && errors == 0,
            TechnicalDetails = "Only the allocated test region was exercised; this is not a guarantee for the entire physical RAM. For full coverage, run Windows Memory Diagnostic (mdsched.exe).",
        };
    }

    internal static double MeasureRead(long sizeBytes, CancellationToken ct)
    {
        const int chunk = 1 << 22; // 4 MB chunks to stay cache-cold-ish and GC-friendly
        var chunks = (int)Math.Max(1, sizeBytes / chunk);
        var buf = new byte[chunk];
        new Random(42).NextBytes(buf);
        // Warm up.
        Consume(buf);
        var sw = Stopwatch.StartNew();
        long total = 0;
        for (var i = 0; i < chunks; i++)
        {
            ct.ThrowIfCancellationRequested();
            total += Consume(buf);
        }
        sw.Stop();
        GC.KeepAlive(total);
        return chunks * (double)chunk / Math.Max(sw.Elapsed.TotalSeconds, 1e-6) / 1024 / 1024;
    }

    internal static double MeasureWrite(long sizeBytes, CancellationToken ct)
    {
        const int chunk = 1 << 22;
        var chunks = (int)Math.Max(1, sizeBytes / chunk);
        var buf = new byte[chunk];
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < chunks; i++)
        {
            ct.ThrowIfCancellationRequested();
            Fill(buf, (byte)(i & 0xFF));
        }
        sw.Stop();
        GC.KeepAlive(buf);
        return chunks * (double)chunk / Math.Max(sw.Elapsed.TotalSeconds, 1e-6) / 1024 / 1024;
    }

    internal static double MeasureCopy(long sizeBytes, CancellationToken ct)
    {
        const int chunk = 1 << 22;
        var chunks = (int)Math.Max(1, sizeBytes / chunk);
        var src = new byte[chunk];
        var dst = new byte[chunk];
        new Random(7).NextBytes(src);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < chunks; i++)
        {
            ct.ThrowIfCancellationRequested();
            Buffer.BlockCopy(src, 0, dst, 0, chunk);
        }
        sw.Stop();
        GC.KeepAlive(dst);
        return chunks * (double)chunk / Math.Max(sw.Elapsed.TotalSeconds, 1e-6) / 1024 / 1024;
    }

    internal static double MeasureLatency(CancellationToken ct)
    {
        // Pointer-chasing over 64 MB with pseudo-random stride defeats prefetching.
        const int count = 1 << 24; // 16M ints = 64 MB
        var arr = new int[count];
        var rnd = new Random(1234);
        var perm = new int[1 << 16];
        for (var i = 0; i < perm.Length; i++) perm[i] = rnd.Next(count);
        const int steps = 2_000_000;
        // Warm up.
        var x = 0;
        for (var i = 0; i < 100_000; i++) x = perm[x & (perm.Length - 1)] ^ arr[x % count];
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < steps; i++)
        {
            if ((i & 0x3FFFF) == 0) ct.ThrowIfCancellationRequested();
            x = arr[(x ^ perm[i & (perm.Length - 1)]) % count];
        }
        sw.Stop();
        GC.KeepAlive(x);
        return sw.Elapsed.TotalSeconds / steps * 1e9;
    }

    internal static long VerifyPatterns(long sizeBytes, int passes, CancellationToken ct)
    {
        const int chunk = 1 << 22;
        var chunks = (int)Math.Max(1, sizeBytes / chunk);
        var buf = new byte[chunk];
        uint[] patterns = [0x00000000u, 0xFFFFFFFFu, 0x55555555u, 0xAAAAAAAAu, 0x12345678u];
        long errors = 0;
        var span32 = new uint[chunk / 4];
        for (var p = 0; p < passes; p++)
        {
            foreach (var pattern in patterns)
            {
                ct.ThrowIfCancellationRequested();
                var pat = pattern ^ (uint)(p * 0x9E3779B9);
                for (var c = 0; c < chunks; c++)
                {
                    Array.Fill(span32, pat);
                    Buffer.BlockCopy(span32, 0, buf, 0, chunk);
                    // Read back and verify.
                    Buffer.BlockCopy(buf, 0, span32, 0, chunk);
                    for (var i = 0; i < span32.Length; i += 1024)
                        if (span32[i] != pat) { errors++; break; }
                }
            }
        }
        return errors;
    }

    private static long Consume(byte[] buf)
    {
        long acc = 0;
        for (var i = 0; i < buf.Length; i += 64) acc += buf[i];
        return acc;
    }

    private static void Fill(byte[] buf, byte v) => Array.Fill(buf, v);
}
