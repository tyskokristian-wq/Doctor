using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Exceptions;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace PCDoctorPro.Benchmarks.GPU;

/// <summary>
/// Real Direct3D 11 offscreen benchmark: procedural scene, rotating objects,
/// per-frame GPU-synchronized timing (staging readback forces completion).
/// Software adapters (WARP/Basic Render) are detected and never reported
/// as physical GPU results.
/// </summary>
public sealed class GpuBenchmark : IBenchmark
{
    private readonly ILogger<GpuBenchmark> _log;

    public GpuBenchmark(ILogger<GpuBenchmark> log) => _log = log;

    public TestKind Kind => TestKind.GpuRender;
    public string Name => "GPU 3D render";
    public string AlgorithmVersion => AlgorithmVersions.GpuV1;
    public string Description => "Direct3D 11 offscreen scene with FPS, frame times, 1%/0.1% lows and thermal tracking.";
    public bool RequiresAdmin => false;
    public bool IsDestructive => false;
    public bool RequiresUserConfirmation => false;

    public Task<BenchmarkCapability> CheckCapabilityAsync(BenchmarkContext context, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromResult(BenchmarkCapability.Blocked("GPU benchmark requires Windows with Direct3D 11."));
        var adapter = GpuDeviceProbe.PickAdapter(_log, context.GetOptionInt("gpu_index", 0));
        if (adapter is null)
            return Task.FromResult(BenchmarkCapability.Blocked(
                "No hardware Direct3D 11 adapter found. Software rendering is not used as a GPU result."));
        if (adapter.IsSoftware)
            return Task.FromResult(BenchmarkCapability.Blocked(
                $"Selected adapter '{adapter.Description}' is a software adapter; physical GPU test is unavailable."));
        return Task.FromResult(BenchmarkCapability.Ok($"Adapter: {adapter.Description}"));
    }

    public async Task<TestResultBase> RunAsync(BenchmarkContext context, IProgress<BenchmarkProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var warnings = new List<string>();
        using var timeline = new TimelineCollector(context.Sensors, TimeSpan.FromSeconds(1));

        var preset = context.GetOption("preset", "Medium");
        var width = context.GetOptionInt("width", 1920);
        var height = context.GetOptionInt("height", 1080);
        var seconds = Math.Clamp(context.GetOptionDouble("duration_s", 30), 5, 300);
        var gpuIndex = context.GetOptionInt("gpu_index", 0);
        var gpu = context.Machine.Gpus.FirstOrDefault(g => g.Index == gpuIndex)
            ?? context.Machine.Gpus.FirstOrDefault();

        var scene = GpuSceneBuilder.Build(preset);
        var frameTimes = new List<double>();
        long frames = 0;
        string renderApi = "Direct3D 11";

        await Task.Run(() =>
        {
            using var renderer = new D3D11OffscreenRenderer(width, height, _log);
            renderApi = $"Direct3D 11 ({renderer.AdapterDescription}, FL {renderer.FeatureLevel})";
            // Warm-up (not measured).
            renderer.RenderLoop(scene, TimeSpan.FromSeconds(3), null, ct);
            // Cold segment for warm-up loss comparison.
            var cold = renderer.RenderLoop(scene, TimeSpan.FromSeconds(5), null, ct);
            // Main measurement.
            var sw = Stopwatch.StartNew();
            renderer.RenderLoop(scene, TimeSpan.FromSeconds(seconds), ft =>
            {
                frameTimes.Add(ft);
                frames++;
                if (frames % 60 == 0)
                    progress.Report(new BenchmarkProgress
                    {
                        Fraction = Math.Clamp(sw.Elapsed.TotalSeconds / seconds, 0, 1),
                        Phase = "Rendering",
                        Detail = $"{frames} frames, avg {(frameTimes.Count > 0 ? 1000.0 / frameTimes.Average() : 0):F0} FPS",
                        EstimatedRemaining = TimeSpan.FromSeconds(Math.Max(0, seconds - sw.Elapsed.TotalSeconds)),
                    });
            }, ct);
            sw.Stop();
            // Warm segment.
            var warm = renderer.RenderLoop(scene, TimeSpan.FromSeconds(5), null, ct);
            WarmupLossPct = cold.avgFps > 0 ? (cold.avgFps - warm.avgFps) / cold.avgFps * 100.0 : 0;
        }, ct);

        if (frames < 10)
            throw new HardwareNotAvailableException("GPU produced too few frames; test is invalid.");

        frameTimes.Sort();
        var avgMs = frameTimes.Average();
        var avgFps = 1000.0 / Math.Max(avgMs, 1e-6);
        var minFps = 1000.0 / Math.Max(frameTimes[^1], 1e-6);
        var maxFps = 1000.0 / Math.Max(frameTimes[0], 1e-6);
        var p1 = Statistics.Percentile(frameTimes, 0.99);
        var p01 = frameTimes.Count >= 1000 ? Statistics.Percentile(frameTimes, 0.999) : (double?)null;
        var stdDev = Math.Sqrt(frameTimes.Average(t => (t - avgMs) * (t - avgMs)));
        var cv = avgMs > 0 ? stdDev / avgMs * 100 : 0;
        var stability = Statistics.StabilityFromCv(cv);

        var finished = DateTimeOffset.UtcNow;
        var samples = timeline.Samples;
        var gpuLimit = gpu?.ThermalLimitCelsius;
        var (throttling, evidence) = ThrottleAnalyzer.Analyze(samples, gpuLimit, WarmupLossPct);

        progress.Report(new BenchmarkProgress { Fraction = 1, Phase = "Done" });
        return new GpuTestResult
        {
            Kind = Kind, Name = Name, AlgorithmVersion = AlgorithmVersion,
            Status = TestStatus.Completed, StartedAtUtc = started, FinishedAtUtc = finished,
            Duration = finished - started,
            SettingsSummary = $"{preset} {width}x{height}, {seconds:F0}s",
            Warnings = warnings, Timeline = samples,
            MaxGpuTempC = samples.Where(s => s.GpuTempC.HasValue).Select(s => s.GpuTempC!.Value).DefaultIfEmpty().Max(),
            MaxCpuTempC = samples.Where(s => s.CpuTempC.HasValue).Select(s => s.CpuTempC!.Value).DefaultIfEmpty().Max(),
            ThrottleEvidence = evidence, ThrottlingDetected = throttling,
            GpuIndex = gpuIndex, GpuName = gpu?.Name ?? "Unknown",
            Width = width, Height = height, QualityPreset = preset,
            AvgFps = avgFps, MinFps = minFps, MaxFps = maxFps,
            P1LowFps = 1000.0 / Math.Max(p1, 1e-6),
            P01LowFps = p01.HasValue ? 1000.0 / Math.Max(p01.Value, 1e-6) : null,
            AvgFrameTimeMs = avgMs, FrameTimeStdDevMs = stdDev,
            FrameStabilityPct = stability, FramesRendered = frames,
            MaxPowerW = samples.Where(s => s.GpuPowerW.HasValue).Select(s => s.GpuPowerW!.Value).DefaultIfEmpty().Max(),
            WarmupLossPct = WarmupLossPct,
            RenderApi = renderApi, IsSoftwareRendering = false,
        };
    }

    private double WarmupLossPct { get; set; }
}

/// <summary>Procedural scene description: vertex data generated in code (no external assets).</summary>
public sealed record GpuScene(int TriangleCount, float[] Vertices, int[] Indices, string Description);

public static class GpuSceneBuilder
{
    public static GpuScene Build(string preset)
    {
        var rings = preset switch
        {
            "Light" => 24,
            "High" => 160,
            "Extreme" => 400,
            _ => 64, // Medium
        };
        // Procedural "city of pyramids + particle ring": each ring adds rotating quads.
        var verts = new List<float>();
        var idx = new List<int>();
        var rnd = new Random(1234);
        for (var r = 0; r < rings; r++)
        {
            var angle = r * Math.PI * 2 / rings;
            var radius = 0.15 + 0.75 * r / rings;
            var cx = (float)(Math.Cos(angle) * radius);
            var cy = (float)(Math.Sin(angle) * radius);
            var s = 0.02f + (float)rnd.NextDouble() * 0.05f;
            var shade = 0.3f + 0.7f * r / rings;
            var baseIdx = verts.Count / 7;
            // Two triangles (quad) with position (x,y,z) + color (r,g,b,a).
            AddVertex(verts, cx - s, cy - s, 0.5f, shade, 0.2f, 1 - shade, 1);
            AddVertex(verts, cx + s, cy - s, 0.5f, 0.2f, shade, 0.6f, 1);
            AddVertex(verts, cx + s, cy + s, 0.5f, 1 - shade, 0.5f, shade, 1);
            AddVertex(verts, cx - s, cy + s, 0.5f, shade, 1 - shade, 0.4f, 1);
            idx.AddRange(new[] { baseIdx, baseIdx + 1, baseIdx + 2, baseIdx, baseIdx + 2, baseIdx + 3 });
        }
        return new GpuScene(idx.Count / 3, verts.ToArray(), idx.ToArray(),
            $"{preset}: {idx.Count / 3} triangles, {rings} procedural objects");
    }

    private static void AddVertex(List<float> v, float x, float y, float z, float r, float g, float b, float a)
    {
        v.Add(x); v.Add(y); v.Add(z); v.Add(r); v.Add(g); v.Add(b); v.Add(a);
    }
}
