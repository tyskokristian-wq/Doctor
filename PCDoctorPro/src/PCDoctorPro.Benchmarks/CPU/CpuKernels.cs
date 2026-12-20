using System.Runtime.CompilerServices;

namespace PCDoctorPro.Benchmarks.CPU;

/// <summary>
/// Deterministic compute kernels with known checksums. Results are consumed
/// (checksummed and verified), so the JIT cannot eliminate the work.
/// </summary>
internal static class CpuKernels
{
    // SplitMix64-style deterministic PRNG.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Next(ref ulong state)
    {
        var z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Integer workload: hashing + bit diffusion. Returns (ops, checksum).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (long ops, ulong checksum) Integer(ulong seed, long iterations)
    {
        ulong state = seed == 0 ? 0x123456789ABCDEFUL : seed;
        ulong acc = 0;
        for (long i = 0; i < iterations; i++)
        {
            var v = Next(ref state);
            v ^= v >> 29; v *= 0x165667B19E3779F9UL; v ^= v >> 32;
            acc += v ^ (ulong)i;
            acc = (acc << 13) | (acc >> 51);
        }
        return (iterations * 8, acc);
    }

    /// <summary>Floating-point workload: polynomial + trigonometry mix.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (long ops, ulong checksum) FloatingPoint(ulong seed, long iterations)
    {
        double x = (seed % 1000) * 0.001 + 0.5;
        double acc = 0;
        for (long i = 0; i < iterations; i++)
        {
            // Horner polynomial + periodic transcendentals.
            var p = ((x * 1.7 + 0.3) * x - 2.1) * x + 0.7;
            x = p - Math.Floor(p) + 0.001;
            if ((i & 0xFF) == 0) acc += Math.Sin(x * 6.2831) * Math.Cos(x * 12.566);
            acc += x;
        }
        var bits = BitConverter.DoubleToInt64Bits(acc);
        return (iterations * 6, (ulong)bits);
    }

    /// <summary>Array streaming workload over caller-provided buffer.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (long ops, ulong checksum) ArrayPass(int[] buffer, int passes)
    {
        ulong acc = 0;
        for (var p = 0; p < passes; p++)
        {
            for (var i = 0; i < buffer.Length; i++)
            {
                var v = buffer[i] * 1103515245 + 12345 + p;
                v ^= v >> 13;
                buffer[i] = v;
                acc += (ulong)(uint)v;
            }
        }
        return ((long)buffer.Length * passes * 3, acc);
    }

    /// <summary>Blocked matrix multiply C = A*B (NxN floats). Deterministic init.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (long ops, ulong checksum) MatrixMultiply(float[] a, float[] b, float[] c, int n)
    {
        const int block = 32;
        Array.Clear(c);
        for (var ii = 0; ii < n; ii += block)
            for (var kk = 0; kk < n; kk += block)
                for (var jj = 0; jj < n; jj += block)
                    for (var i = ii; i < Math.Min(ii + block, n); i++)
                        for (var k = kk; k < Math.Min(kk + block, n); k++)
                        {
                            var aik = a[i * n + k];
                            for (var j = jj; j < Math.Min(jj + block, n); j++)
                                c[i * n + j] += aik * b[k * n + j];
                        }
        // Checksum via reinterpreted bits (deterministic for same input/order).
        ulong acc = 1469598103934665603UL;
        for (var i = 0; i < c.Length; i += 7)
        {
            acc ^= (ulong)BitConverter.SingleToInt32Bits(c[i]);
            acc *= 1099511628211UL;
        }
        return (2L * n * n * n, acc);
    }

    public static void InitMatrix(float[] m, int n, uint seed)
    {
        var s = seed;
        for (var i = 0; i < m.Length; i++)
        {
            s = s * 1664525u + 1013904223u;
            m[i] = ((s >> 8) & 0xFFFF) / 65536.0f - 0.5f;
        }
    }

    public static void InitArray(int[] buffer, uint seed)
    {
        var s = seed;
        for (var i = 0; i < buffer.Length; i++)
        {
            s = s * 1664525u + 1013904223u;
            buffer[i] = (int)s;
        }
    }
}
