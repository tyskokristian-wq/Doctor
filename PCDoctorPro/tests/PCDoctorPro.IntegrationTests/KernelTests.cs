using PCDoctorPro.Benchmarks.CPU;
using PCDoctorPro.Benchmarks.GPU;
using PCDoctorPro.Benchmarks.Memory;
using PCDoctorPro.Benchmarks.Storage;
using PCDoctorPro.Core.Constants;

namespace PCDoctorPro.IntegrationTests;

/// <summary>Fast, safe kernel checks (milliseconds of CPU, small temp files only).</summary>
[Trait("Category", "Safe")]
public sealed class KernelTests
{
    [Fact]
    public void IntegerKernel_IsDeterministic()
    {
        var (_, c1) = CpuKernels.Integer(1234, 50_000);
        var (_, c2) = CpuKernels.Integer(1234, 50_000);
        Assert.Equal(c1, c2);
        var (_, c3) = CpuKernels.Integer(9999, 50_000);
        Assert.NotEqual(c1, c3);
    }

    [Fact]
    public void FloatKernel_IsDeterministic()
    {
        var (_, c1) = CpuKernels.FloatingPoint(42, 20_000);
        var (_, c2) = CpuKernels.FloatingPoint(42, 20_000);
        Assert.Equal(c1, c2);
    }

    [Fact]
    public void MatrixKernel_IsDeterministic()
    {
        const int n = 32;
        var a = new float[n * n]; var b = new float[n * n]; var c = new float[n * n];
        CpuKernels.InitMatrix(a, n, 1);
        CpuKernels.InitMatrix(b, n, 2);
        var (ops, c1) = CpuKernels.MatrixMultiply(a, b, c, n);
        var (ops2, c2) = CpuKernels.MatrixMultiply(a, b, c, n);
        Assert.Equal(2L * n * n * n, ops);
        Assert.Equal(c1, c2);
    }

    [Fact]
    public void MemoryPatterns_PassOnHealthyRam()
    {
        var errors = MemoryBenchmark.VerifyPatterns(4L * 1024 * 1024, 1, CancellationToken.None);
        Assert.Equal(0, errors);
    }

    [Fact]
    public void MemoryMeasures_ArePositive()
    {
        Assert.True(MemoryBenchmark.MeasureRead(4L * 1024 * 1024, CancellationToken.None) > 0);
        Assert.True(MemoryBenchmark.MeasureWrite(4L * 1024 * 1024, CancellationToken.None) > 0);
        Assert.True(MemoryBenchmark.MeasureCopy(4L * 1024 * 1024, CancellationToken.None) > 0);
        Assert.True(MemoryBenchmark.MeasureLatency(CancellationToken.None) > 0);
    }

    [Fact]
    public void StorageBenchmark_CreatesAndCleansOwnFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"pcd_st_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, AppConstants.TempFilePrefix + "test.tmp");
            StorageBenchmark.CreateTestFile(path, 4L * 1024 * 1024, CancellationToken.None);
            Assert.True(File.Exists(path));
            Assert.True(StorageBenchmark.SequentialRead(path, CancellationToken.None) > 0);
            Assert.True(StorageBenchmark.TryDelete(path));
            Assert.False(File.Exists(path));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* Best-effort cleanup path: must never throw. */ }
        }
    }

    [Fact]
    public void StorageTryDelete_RefusesForeignFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"pcd_st_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var foreign = Path.Combine(dir, "user-document.txt");
            File.WriteAllText(foreign, "do not delete");
            Assert.False(StorageBenchmark.TryDelete(foreign));
            Assert.True(File.Exists(foreign));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* Best-effort cleanup path: must never throw. */ }
        }
    }

    [Fact]
    public void GpuSceneBuilder_BuildsProceduralGeometry()
    {
        var light = GpuSceneBuilder.Build("Light");
        var extreme = GpuSceneBuilder.Build("Extreme");
        Assert.True(light.TriangleCount > 0);
        Assert.True(extreme.TriangleCount > light.TriangleCount);
        Assert.True(light.Vertices.Length % 7 == 0);
        Assert.True(light.Indices.Length % 3 == 0);
    }
}
