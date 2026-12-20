using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PCDoctorPro.Core.Interfaces;

namespace PCDoctorPro.Benchmarks.GPU;

/// <summary>Sustained GPU load driver for stress tests (reuses the D3D11 renderer).</summary>
public static class GpuLoadDriver
{
    public static async Task<bool> TryRunAsync(
        BenchmarkContext context,
        TimeSpan duration,
        int loadPct,
        IProgress<Core.Interfaces.BenchmarkProgress> progress,
        CancellationToken ct)
    {
        try
        {
            return await Task.Run(() =>
            {
                using var renderer = new D3D11OffscreenRenderer(1280, 720, NullLogger.Instance);
                var scene = GpuSceneBuilder.Build(loadPct >= 75 ? "High" : "Medium");
                var deadline = DateTime.UtcNow + duration;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                // Duty-cycle full frames for partial loads.
                while (DateTime.UtcNow < deadline)
                {
                    ct.ThrowIfCancellationRequested();
                    var busyMs = (int)(500 * loadPct / 100.0);
                    renderer.RenderLoop(scene, TimeSpan.FromMilliseconds(Math.Max(50, busyMs)), null, ct);
                    var idle = 500 - busyMs;
                    if (idle > 0) Thread.Sleep(idle);
                    progress.Report(new BenchmarkProgress
                    {
                        Fraction = Math.Clamp(sw.Elapsed / duration, 0, 1),
                        Phase = "GPU load",
                    });
                }
                return true;
            }, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            NullLogger.Instance.LogWarning(ex, "GPU load driver failed");
            return false;
        }
    }
}
