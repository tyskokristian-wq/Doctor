using System.Diagnostics;
using System.Runtime.InteropServices;
using PCDoctor.Core.Models;

namespace PCDoctor.Core.Benchmarks;

/// <summary>Тест накопителя без кэша ОС: последовательные чтение/запись и случайное чтение 4K.</summary>
public static unsafe class DiskBenchmark
{
    private const FileOptions NoBuffering = (FileOptions)0x20000000;

    public static Task<DiskBenchResult> RunAsync(string driveRoot, int sizeMb, IProgress<string>? progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            var result = new DiskBenchResult { Drive = driveRoot.TrimEnd('\\') };
            var drive = new DriveInfo(driveRoot);
            result.FreePercent = Math.Round(100.0 * drive.AvailableFreeSpace / drive.TotalSize, 1);
            long need = (long)sizeMb * 1024 * 1024;
            if (drive.AvailableFreeSpace < need * 2)
                sizeMb = (int)Math.Max(64, drive.AvailableFreeSpace / 4 / 1024 / 1024);
            need = (long)sizeMb * 1024 * 1024;

            string dir = Path.Combine(driveRoot, "PCDoctorTemp");
            if (driveRoot.TrimEnd('\\').Equals((Environment.GetEnvironmentVariable("SystemDrive") ?? "C:"), StringComparison.OrdinalIgnoreCase))
                dir = Path.Combine(Path.GetTempPath(), "PCDoctorTemp");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "disktest.bin");

            const int block = 8 * 1024 * 1024;
            byte* buf = (byte*)NativeMemory.AlignedAlloc(block, 4096);
            try
            {
                new Random(1).NextBytes(new Span<byte>(buf, block)); // несжимаемые данные

                // --- Последовательная запись ---
                progress?.Report($"Диск {result.Drive}: последовательная запись {sizeMb} МБ…");
                using (var h = File.OpenHandle(file, FileMode.Create, FileAccess.Write, FileShare.None,
                           NoBuffering | FileOptions.WriteThrough, need))
                {
                    var sw = Stopwatch.StartNew();
                    for (long off = 0; off < need; off += block)
                    {
                        ct.ThrowIfCancellationRequested();
                        RandomAccess.Write(h, new ReadOnlySpan<byte>(buf, block), off);
                    }
                    result.SeqWriteMBs = Math.Round(need / 1048576.0 / sw.Elapsed.TotalSeconds);
                }

                // --- Последовательное чтение ---
                progress?.Report($"Диск {result.Drive}: последовательное чтение…");
                using (var h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.Read, NoBuffering))
                {
                    var sw = Stopwatch.StartNew();
                    for (long off = 0; off < need; off += block)
                    {
                        ct.ThrowIfCancellationRequested();
                        RandomAccess.Read(h, new Span<byte>(buf, block), off);
                    }
                    result.SeqReadMBs = Math.Round(need / 1048576.0 / sw.Elapsed.TotalSeconds);
                }

                // --- Случайное чтение 4K (QD1, 4 потока по очереди не используем — честный QD1) ---
                progress?.Report($"Диск {result.Drive}: случайное чтение 4K…");
                using (var h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.Read, NoBuffering | FileOptions.RandomAccess))
                {
                    var rng = new Random(7);
                    long blocks4k = need / 4096;
                    long ops = 0;
                    var sw = Stopwatch.StartNew();
                    while (sw.Elapsed.TotalSeconds < 5)
                    {
                        if ((ops & 255) == 0) ct.ThrowIfCancellationRequested();
                        long off = rng.NextInt64(blocks4k) * 4096;
                        RandomAccess.Read(h, new Span<byte>(buf, 4096), off);
                        ops++;
                    }
                    result.Random4KIops = Math.Round(ops / sw.Elapsed.TotalSeconds);
                    result.Random4KReadMBs = Math.Round(result.Random4KIops * 4096 / 1048576.0, 1);
                }
            }
            finally
            {
                NativeMemory.AlignedFree(buf);
                try { File.Delete(file); } catch { }
                try { Directory.Delete(dir, false); } catch { }
            }
            return result;
        }, ct);
}
