using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using PCDoctor.Core.Models;

namespace PCDoctor.Core.Benchmarks;

/// <summary>Тест оперативной памяти: пропускная способность (чтение/запись/копирование) и задержка.</summary>
public static unsafe class MemoryBenchmark
{
    public static Task<MemoryBenchResult> RunAsync(int ratedMhz, int channels, IProgress<string>? progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            var r = new MemoryBenchResult();
            // Буфер 512 МБ (на системах с малым объёмом свободной памяти — 256 МБ)
            long avail = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            nuint size = avail > 6L * 1024 * 1024 * 1024 ? 512u * 1024 * 1024 : 256u * 1024 * 1024;
            int threads = Math.Max(1, Environment.ProcessorCount);

            byte* a = (byte*)NativeMemory.AlignedAlloc(size, 4096);
            byte* b = (byte*)NativeMemory.AlignedAlloc(size, 4096);
            try
            {
                // Прогрев: прикасаемся к страницам
                NativeMemory.Fill(a, size, 1);
                NativeMemory.Fill(b, size, 2);
                ct.ThrowIfCancellationRequested();

                progress?.Report("Память: скорость записи…");
                r.WriteGBs = Best(3, () => Parallel(threads, size, (off, len) => WriteBlock(a + off, len)), size, ct);
                progress?.Report("Память: скорость чтения…");
                r.ReadGBs = Best(3, () => Parallel(threads, size, (off, len) => ReadBlock(a + off, len)), size, ct);
                progress?.Report("Память: копирование…");
                r.CopyGBs = Best(3, () => Parallel(threads, size, (off, len) => Buffer.MemoryCopy(a + off, b + off, len, len)), size, ct);
                progress?.Report("Память: задержка…");
                r.LatencyNs = MeasureLatency(ct);
            }
            finally
            {
                NativeMemory.AlignedFree(a);
                NativeMemory.AlignedFree(b);
            }

            // Теоретический пик DDR: МТ/с × 8 байт × каналы
            if (ratedMhz > 0)
                r.TheoreticalGBs = Math.Round(ratedMhz * 8.0 * channels / 1000.0, 1);
            r.ReadGBs = Math.Round(r.ReadGBs, 1);
            r.WriteGBs = Math.Round(r.WriteGBs, 1);
            r.CopyGBs = Math.Round(r.CopyGBs, 1);
            r.LatencyNs = Math.Round(r.LatencyNs, 1);
            return r;
        }, ct);

    private static double Best(int runs, Func<double> action, nuint size, CancellationToken ct)
    {
        double best = double.MaxValue;
        for (int i = 0; i < runs; i++)
        {
            ct.ThrowIfCancellationRequested();
            best = Math.Min(best, action());
        }
        return size / best / 1e9;
    }

    /// <summary>Выполняет действие по частям в N потоках, возвращает время в секундах.</summary>
    private static double Parallel(int threads, nuint size, Action<nuint, nuint> block)
    {
        nuint chunk = size / (nuint)threads & ~(nuint)63;
        var sw = Stopwatch.StartNew();
        System.Threading.Tasks.Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
        {
            nuint off = chunk * (nuint)i;
            nuint len = i == threads - 1 ? size - off : chunk;
            block(off, len);
        });
        return sw.Elapsed.TotalSeconds;
    }

    private static void WriteBlock(byte* p, nuint len)
    {
        var v = new Vector<byte>(7);
        int step = Vector<byte>.Count;
        nuint n = len / (nuint)step;
        var vp = (Vector<byte>*)p;
        for (nuint i = 0; i < n; i++) vp[i] = v;
    }

    private static long _sink;

    private static void ReadBlock(byte* p, nuint len)
    {
        var acc = Vector<long>.Zero;
        nuint n = len / (nuint)Vector<byte>.Count;
        var vp = (Vector<long>*)p;
        for (nuint i = 0; i < n; i++) acc += vp[i];
        Interlocked.Add(ref _sink, Vector.Dot(acc, Vector<long>.One));
    }

    /// <summary>Случайный обход связанного списка в 256 МБ — время одного обращения в DRAM.</summary>
    private static double MeasureLatency(CancellationToken ct)
    {
        const int count = 32 * 1024 * 1024; // 32M × 8 байт = 256 МБ
        nuint bytes = (nuint)count * sizeof(long);
        long* arr = (long*)NativeMemory.AlignedAlloc(bytes, 4096);
        try
        {
            // Случайная перестановка (один цикл, алгоритм Саттоло)
            var rng = new Random(12345);
            for (int i = 0; i < count; i++) arr[i] = i;
            for (int i = count - 1; i > 0; i--)
            {
                int j = rng.Next(i);
                (arr[i], arr[j]) = (arr[j], arr[i]);
            }
            ct.ThrowIfCancellationRequested();

            const int hops = 20_000_000;
            long idx = 0;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < hops; i++) idx = arr[idx];
            sw.Stop();
            _sink += idx;
            return sw.Elapsed.TotalMilliseconds * 1e6 / hops;
        }
        finally
        {
            NativeMemory.AlignedFree(arr);
        }
    }
}
