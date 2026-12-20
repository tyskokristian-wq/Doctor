using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.Storage;

/// <summary>
/// Storage benchmarks using only unique temporary files. Safety rules:
/// free-space check, write confirmation handled by caller, cleanup on
/// completion/cancel, never touches user files, blocks on critical SMART.
/// </summary>
public sealed class StorageBenchmark : IBenchmark
{
    private readonly ILogger<StorageBenchmark> _log;
    private readonly TestKind _kind;

    public StorageBenchmark(ILogger<StorageBenchmark> log, TestKind kind = TestKind.StorageSequentialRead)
    {
        _log = log;
        _kind = kind;
    }

    public TestKind Kind => _kind;
    public string Name => _kind switch
    {
        TestKind.StorageSequentialWrite => "Storage sequential write",
        TestKind.StorageRandomRead => "Storage random read",
        TestKind.StorageRandomWrite => "Storage random write",
        TestKind.StorageLatency => "Storage latency",
        _ => "Storage sequential read",
    };
    public string AlgorithmVersion => AlgorithmVersions.StorageV1;
    public string Description => "Sequential/random read/write and latency using disposable test files.";
    public bool RequiresAdmin => false;
    public bool IsDestructive => false;
    public bool RequiresUserConfirmation => IsWriteTest(_kind);

    public static bool IsWriteTest(TestKind kind)
        => kind is TestKind.StorageSequentialWrite or TestKind.StorageRandomWrite;

    public Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct)
    {
        var driveIndex = context.GetOptionInt("drive_index", 0);
        var drive = context.Machine.Storage.FirstOrDefault(d => d.Index == driveIndex);
        if (drive is not null && (drive.CriticalWarnings.Count > 0 || drive.SmartOk == false) && IsWriteTest(_kind))
            return Task.FromResult(BenchmarkCapability.Blocked(
                $"Write tests are blocked on '{drive.Model}': critical health warnings present."));
        var dir = ResolveDirectory(context, drive);
        if (dir is null)
            return Task.FromResult(BenchmarkCapability.Blocked("No writable test directory for the selected drive."));
        var sizeMb = context.GetOptionInt("size_mb", 256);
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir)) ?? dir;
            var di = new DriveInfo(root);
            var need = (long)sizeMb * 1024 * 1024 * 2; // test file + headroom
            if (di.AvailableFreeSpace < need + 512L * 1024 * 1024)
                return Task.FromResult(BenchmarkCapability.Blocked(
                    $"Not enough free space on {root} (need ~{(need / 1024 / 1024) + 512} MB free)."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BenchmarkCapability.Blocked($"Cannot verify free space: {ex.Message}"));
        }
        if (IsWriteTest(_kind))
            return Task.FromResult(BenchmarkCapability.Ok(
                "Write tests cause additional SSD wear. Only unique temporary files are used and removed afterwards."));
        return Task.FromResult(BenchmarkCapability.Ok());
    }

    public async Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        using var timeline = new TimelineCollector(context.Sensors, TimeSpan.FromSeconds(1));

        var driveIndex = context.GetOptionInt("drive_index", 0);
        var drive = context.Machine.Storage.FirstOrDefault(d => d.Index == driveIndex);
        var dir = ResolveDirectory(context, drive)!;
        var sizeMb = Math.Clamp(context.GetOptionInt("size_mb", 256), 64, 4096);
        var testBytes = (long)sizeMb * 1024 * 1024;
        var filePath = Path.Combine(dir, $"{AppConstants.TempFilePrefix}{Guid.NewGuid():N}.tmp");

        double? seqRead = null, seqWrite = null, randRead = null, randWrite = null;
        double? randReadIops = null, randWriteIops = null, latencyUs = null;
        var cleaned = false;
        try
        {
            // Ensure the file exists for read tests (created once, then read).
            if (!IsWriteTest(_kind) || _kind == TestKind.StorageLatency)
            {
                progress.Report(new BenchmarkProgress { Fraction = 0.05, Phase = "Preparing test file" });
                await Task.Run(() => CreateTestFile(filePath, testBytes, ct), ct);
            }
            switch (_kind)
            {
                case TestKind.StorageSequentialRead:
                    progress.Report(new BenchmarkProgress { Fraction = 0.2, Phase = "Sequential read" });
                    seqRead = await Task.Run(() => SequentialRead(filePath, ct), ct);
                    break;
                case TestKind.StorageSequentialWrite:
                    progress.Report(new BenchmarkProgress { Fraction = 0.2, Phase = "Sequential write" });
                    seqWrite = await Task.Run(() => SequentialWrite(filePath, testBytes, ct), ct);
                    break;
                case TestKind.StorageRandomRead:
                    progress.Report(new BenchmarkProgress { Fraction = 0.2, Phase = "Random read (4K)" });
                    (randRead, randReadIops, latencyUs) = await Task.Run(() => RandomRead(filePath, ct), ct);
                    break;
                case TestKind.StorageRandomWrite:
                    progress.Report(new BenchmarkProgress { Fraction = 0.2, Phase = "Random write (4K)" });
                    (randWrite, randWriteIops) = await Task.Run(() => RandomWrite(filePath, testBytes, ct), ct);
                    break;
                case TestKind.StorageLatency:
                    progress.Report(new BenchmarkProgress { Fraction = 0.2, Phase = "Latency" });
                    latencyUs = await Task.Run(() => ReadLatency(filePath, ct), ct);
                    break;
            }
            progress.Report(new BenchmarkProgress { Fraction = 1, Phase = "Done" });
        }
        finally
        {
            cleaned = TryDelete(filePath);
            if (!cleaned) warnings.Add("Temporary test file could not be removed; it will be cleaned on next startup.");
        }

        var finished = DateTimeOffset.UtcNow;
        return new StorageTestResult
        {
            Kind = _kind, Name = Name, AlgorithmVersion = AlgorithmVersion,
            Status = TestStatus.Completed, StartedAtUtc = started, FinishedAtUtc = finished,
            Duration = finished - started,
            SettingsSummary = $"drive={drive?.Model ?? "?"}, size={sizeMb}MB",
            Warnings = warnings, Timeline = timeline.Samples,
            StorageIndex = driveIndex, DriveModel = drive?.Model ?? "Unknown",
            TestPath = dir, TestFileBytes = testBytes,
            SeqReadMBps = seqRead, SeqWriteMBps = seqWrite,
            RandReadMBps = randRead, RandWriteMBps = randWrite,
            RandReadIops = randReadIops, RandWriteIops = randWriteIops,
            AvgLatencyUs = latencyUs,
            WriteTestPerformed = IsWriteTest(_kind),
            TempFileCleanedUp = cleaned,
        };
    }

    private static string? ResolveDirectory(BenchmarkContext context, StorageInfo? drive)
    {
        var explicitDir = context.GetOption("directory", "");
        if (!string.IsNullOrWhiteSpace(explicitDir) && Directory.Exists(explicitDir))
            return explicitDir;
        if (drive?.LogicalDrives.Count > 0)
        {
            foreach (var ld in drive.LogicalDrives)
            {
                var root = ld.EndsWith("\\") ? ld : ld + "\\";
                if (Directory.Exists(root))
                {
                    try
                    {
                        var test = Path.Combine(root, $"{AppConstants.TempFilePrefix}writetest.tmp");
                        File.WriteAllBytes(test, new byte[1]);
                        File.Delete(test);
                        return root;
                    }
                    catch { /* Best-effort cleanup path: must never throw. */ }
                }
            }
        }
        // Fallback: system temp (still only our own unique files).
        return Path.GetTempPath();
    }

    internal static void CreateTestFile(string path, long bytes, CancellationToken ct)
    {
        var rnd = new Random(SeedFrom(path));
        var chunk = new byte[1 << 20];
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.WriteThrough);
        long left = bytes;
        while (left > 0)
        {
            ct.ThrowIfCancellationRequested();
            rnd.NextBytes(chunk);
            var n = (int)Math.Min(chunk.Length, left);
            fs.Write(chunk, 0, n);
            left -= n;
        }
        fs.Flush(true);
    }

    internal static double SequentialRead(string path, CancellationToken ct)
    {
        var buf = new byte[1 << 20];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var sw = Stopwatch.StartNew();
        long total = 0;
        int n;
        while ((n = fs.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            total += n;
            GC.KeepAlive(buf[0]);
        }
        sw.Stop();
        return total / Math.Max(sw.Elapsed.TotalSeconds, 1e-6) / 1024 / 1024;
    }

    internal static double SequentialWrite(string path, long bytes, CancellationToken ct)
    {
        var rnd = new Random(99);
        var chunk = new byte[1 << 20];
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.WriteThrough);
        var sw = Stopwatch.StartNew();
        long left = bytes;
        while (left > 0)
        {
            ct.ThrowIfCancellationRequested();
            rnd.NextBytes(chunk);
            var n = (int)Math.Min(chunk.Length, left);
            fs.Write(chunk, 0, n);
            left -= n;
        }
        fs.Flush(true);
        sw.Stop();
        return bytes / Math.Max(sw.Elapsed.TotalSeconds, 1e-6) / 1024 / 1024;
    }

    internal static (double mbps, double iops, double latencyUs) RandomRead(string path, CancellationToken ct)
    {
        const int blockSize = 4096;
        const int ops = 4000;
        var fileLen = new FileInfo(path).Length;
        var blocks = Math.Max(1, (int)(fileLen / blockSize));
        var rnd = new Random(7);
        var buf = new byte[blockSize];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, blockSize, FileOptions.RandomAccess);
        // Warm up page cache bypass is not guaranteed; report honest numbers.
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < ops; i++)
        {
            if ((i & 0xFF) == 0) ct.ThrowIfCancellationRequested();
            fs.Seek((long)rnd.Next(blocks) * blockSize, SeekOrigin.Begin);
            var read = 0;
            while (read < blockSize) read += fs.Read(buf, read, blockSize - read);
        }
        sw.Stop();
        var seconds = Math.Max(sw.Elapsed.TotalSeconds, 1e-6);
        var totalBytes = (double)ops * blockSize;
        return (totalBytes / seconds / 1024 / 1024, ops / seconds, seconds / ops * 1e6);
    }

    internal static (double mbps, double iops) RandomWrite(string path, long bytes, CancellationToken ct)
    {
        const int blockSize = 4096;
        const int ops = 2000;
        var blocks = Math.Max(1, (int)(bytes / blockSize));
        var rnd = new Random(13);
        var buf = new byte[blockSize];
        using var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, blockSize, FileOptions.RandomAccess | FileOptions.WriteThrough);
        fs.SetLength(bytes);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < ops; i++)
        {
            if ((i & 0xFF) == 0) ct.ThrowIfCancellationRequested();
            rnd.NextBytes(buf);
            fs.Seek((long)rnd.Next(blocks) * blockSize, SeekOrigin.Begin);
            fs.Write(buf, 0, blockSize);
        }
        fs.Flush(true);
        sw.Stop();
        var seconds = Math.Max(sw.Elapsed.TotalSeconds, 1e-6);
        return ((double)ops * blockSize / seconds / 1024 / 1024, ops / seconds);
    }

    internal static double ReadLatency(string path, CancellationToken ct)
    {
        const int blockSize = 4096;
        const int ops = 1000;
        var fileLen = new FileInfo(path).Length;
        var blocks = Math.Max(1, (int)(fileLen / blockSize));
        var rnd = new Random(21);
        var buf = new byte[blockSize];
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, blockSize, FileOptions.RandomAccess);
        var lat = new List<double>(ops);
        for (var i = 0; i < ops; i++)
        {
            if ((i & 0xFF) == 0) ct.ThrowIfCancellationRequested();
            fs.Seek((long)rnd.Next(blocks) * blockSize, SeekOrigin.Begin);
            var sw = Stopwatch.StartNew();
            var read = 0;
            while (read < blockSize) read += fs.Read(buf, read, blockSize - read);
            sw.Stop();
            lat.Add(sw.Elapsed.TotalMicroseconds());
        }
        lat.Sort();
        return lat[lat.Count / 2];
    }

    internal static bool TryDelete(string path)
    {
        try
        {
            // Only ever delete our own uniquely-named temp files.
            if (!Path.GetFileName(path).StartsWith(AppConstants.TempFilePrefix, StringComparison.Ordinal))
                return false;
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Removes orphaned benchmark temp files from previous crashed runs.</summary>
    public static int CleanupOrphanedTempFiles(params string[] directories)
    {
        var removed = 0;
        foreach (var dir in directories.Where(Directory.Exists))
        {
            string[] files;
            try { files = Directory.GetFiles(dir, AppConstants.TempFilePrefix + "*.tmp"); }
            catch { continue; }
            foreach (var f in files)
                if (TryDelete(f)) removed++;
        }
        return removed;
    }

    private static int SeedFrom(string path) => path.GetHashCode();
}

internal static class StopwatchExtensions
{
    public static double TotalMicroseconds(this TimeSpan t) => t.TotalMilliseconds * 1000.0;
}
