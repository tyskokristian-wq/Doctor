using System.Diagnostics;
using System.Runtime.CompilerServices;
using PCDoctor.Core.Models;

namespace PCDoctor.Core.Benchmarks;

/// <summary>
/// Процессорный тест: смешанная «игровая» нагрузка — физика с плавающей точкой,
/// целочисленные хэши и ветвления, работа с кэшем.
/// </summary>
public static class CpuBenchmark
{
    // Калибровка: ~1000 очков ≈ один поток современного x86 ядра ~3.5–4 ГГц (ориентир для сравнения до/после)
    private const double ScoreScale = 0.25;

    public static async Task<CpuBenchResult> RunAsync(int secondsPerPart, IProgress<string>? progress, CancellationToken ct)
    {
        int threads = Environment.ProcessorCount;
        progress?.Report("Однопоточный тест процессора…");
        double single = await Task.Run(() => Measure(1, secondsPerPart, ct), ct);
        progress?.Report($"Многопоточный тест процессора ({threads} потоков)…");
        double multi = await Task.Run(() => Measure(threads, secondsPerPart, ct), ct);
        return new CpuBenchResult
        {
            SingleThreadScore = Math.Round(single * ScoreScale),
            MultiThreadScore = Math.Round(multi * ScoreScale),
            Threads = threads,
        };
    }

    /// <summary>Возвращает суммарное число рабочих единиц в секунду.</summary>
    private static double Measure(int threads, int seconds, CancellationToken ct)
    {
        long total = 0;
        var sw = Stopwatch.StartNew();
        var until = TimeSpan.FromSeconds(seconds);
        var workers = new Thread[threads];
        for (int i = 0; i < threads; i++)
        {
            int seed = i + 1;
            workers[i] = new Thread(() =>
            {
                long local = 0;
                var state = new WorkState(seed);
                while (sw.Elapsed < until && !ct.IsCancellationRequested)
                {
                    state.Run();
                    local++;
                }
                Interlocked.Add(ref total, local);
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            workers[i].Start();
        }
        foreach (var w in workers) w.Join();
        ct.ThrowIfCancellationRequested();
        return total / sw.Elapsed.TotalSeconds;
    }

    /// <summary>Стресс всех ядер до отмены или истечения времени (для оценки охлаждения).</summary>
    public static Task StressAsync(TimeSpan duration, CancellationToken ct, int? threadCount = null)
    {
        int threads = threadCount ?? Environment.ProcessorCount;
        return Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var workers = new Thread[threads];
            for (int i = 0; i < threads; i++)
            {
                int seed = i + 7;
                workers[i] = new Thread(() =>
                {
                    var state = new WorkState(seed);
                    while (sw.Elapsed < duration && !ct.IsCancellationRequested)
                        state.RunHeavy();
                }) { IsBackground = true };
                workers[i].Start();
            }
            foreach (var w in workers) w.Join();
        }, CancellationToken.None);
    }

    private sealed class WorkState
    {
        private const int N = 4096;
        private readonly float[] _px = new float[N], _py = new float[N], _pz = new float[N];
        private readonly float[] _vx = new float[N], _vy = new float[N], _vz = new float[N];
        private readonly int[] _table = new int[64 * 1024]; // 256 КБ — нагрузка на L2/L3
        private uint _rng;
        public long Sink;

        public WorkState(int seed)
        {
            _rng = (uint)(seed * 2654435761u) | 1;
            for (int i = 0; i < N; i++)
            {
                _px[i] = NextF() * 100; _py[i] = NextF() * 100; _pz[i] = NextF() * 100;
            }
            for (int i = 0; i < _table.Length; i++) _table[i] = (int)Next();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint Next()
        {
            _rng ^= _rng << 13; _rng ^= _rng >> 17; _rng ^= _rng << 5;
            return _rng;
        }

        private float NextF() => (Next() & 0xFFFFFF) / (float)0xFFFFFF;

        public void Run()
        {
            Physics(1);
            Hash(20_000);
        }

        public void RunHeavy()
        {
            Physics(4);
            Hash(80_000);
        }

        private void Physics(int steps)
        {
            const float dt = 0.016f;
            for (int s = 0; s < steps; s++)
            {
                for (int i = 0; i < N; i++)
                {
                    float x = _px[i], y = _py[i], z = _pz[i];
                    float dx = 50 - x, dy = 50 - y, dz = 50 - z;
                    float d2 = dx * dx + dy * dy + dz * dz + 0.5f;
                    float inv = 1f / MathF.Sqrt(d2);
                    float f = 30f * inv * inv;
                    float swirl = MathF.Sin(x * 0.05f) * MathF.Cos(z * 0.05f);
                    _vx[i] = (_vx[i] + (dx * inv * f + swirl) * dt) * 0.999f;
                    _vy[i] = (_vy[i] + (dy * inv * f - 9.8f * dt * 0.1f) * dt) * 0.999f;
                    _vz[i] = (_vz[i] + (dz * inv * f - swirl) * dt) * 0.999f;
                    _px[i] = x + _vx[i];
                    _py[i] = y + _vy[i];
                    _pz[i] = z + _vz[i];
                    if (_py[i] < 0) { _py[i] = -_py[i]; _vy[i] = -_vy[i] * 0.8f; }
                }
            }
        }

        private void Hash(int iterations)
        {
            long acc = Sink;
            int mask = _table.Length - 1;
            uint h = 2166136261;
            for (int i = 0; i < iterations; i++)
            {
                int idx = (int)(h & (uint)mask);
                int v = _table[idx];
                h = (h ^ (uint)v) * 16777619;
                if ((v & 3) == 0) acc += v >> 3;
                else if ((v & 3) == 1) acc ^= (long)v * 31;
                else acc -= v & 0xFF;
                _table[idx] = v + (int)h;
            }
            Sink = acc;
        }
    }
}
