using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.CPU;
using PCDoctorPro.Benchmarks.Memory;
using PCDoctorPro.Benchmarks.Storage;
using PCDoctorPro.Benchmarks.StressTests;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Worker.Jobs;

/// <summary>Runs CPU/RAM/storage/stress jobs inside the isolated worker process.</summary>
public static class WorkerJobs
{
    public static IBenchmark Create(string kind, ILoggerFactory logFactory) => kind switch
    {
        nameof(TestKind.CpuSingleThread) => new CpuBenchmark(logFactory.CreateLogger<CpuBenchmark>(), TestKind.CpuSingleThread),
        nameof(TestKind.CpuMultiThread) => new CpuBenchmark(logFactory.CreateLogger<CpuBenchmark>(), TestKind.CpuMultiThread),
        nameof(TestKind.CpuInteger) => new CpuBenchmark(logFactory.CreateLogger<CpuBenchmark>(), TestKind.CpuInteger),
        nameof(TestKind.CpuFloatingPoint) => new CpuBenchmark(logFactory.CreateLogger<CpuBenchmark>(), TestKind.CpuFloatingPoint),
        nameof(TestKind.CpuArray) => new CpuBenchmark(logFactory.CreateLogger<CpuBenchmark>(), TestKind.CpuArray),
        nameof(TestKind.CpuMatrix) => new CpuBenchmark(logFactory.CreateLogger<CpuBenchmark>(), TestKind.CpuMatrix),
        nameof(TestKind.MemoryBandwidth) => new MemoryBenchmark(logFactory.CreateLogger<MemoryBenchmark>(), TestKind.MemoryBandwidth),
        nameof(TestKind.MemoryLatency) => new MemoryBenchmark(logFactory.CreateLogger<MemoryBenchmark>(), TestKind.MemoryLatency),
        nameof(TestKind.MemoryIntegrity) => new MemoryBenchmark(logFactory.CreateLogger<MemoryBenchmark>(), TestKind.MemoryIntegrity),
        nameof(TestKind.StorageSequentialRead) => new StorageBenchmark(logFactory.CreateLogger<StorageBenchmark>(), TestKind.StorageSequentialRead),
        nameof(TestKind.StorageSequentialWrite) => new StorageBenchmark(logFactory.CreateLogger<StorageBenchmark>(), TestKind.StorageSequentialWrite),
        nameof(TestKind.StorageRandomRead) => new StorageBenchmark(logFactory.CreateLogger<StorageBenchmark>(), TestKind.StorageRandomRead),
        nameof(TestKind.StorageRandomWrite) => new StorageBenchmark(logFactory.CreateLogger<StorageBenchmark>(), TestKind.StorageRandomWrite),
        nameof(TestKind.StorageLatency) => new StorageBenchmark(logFactory.CreateLogger<StorageBenchmark>(), TestKind.StorageLatency),
        nameof(TestKind.StressCpu) => new StressBenchmark(logFactory.CreateLogger<StressBenchmark>(), TestKind.StressCpu),
        nameof(TestKind.StressMemory) => new StressBenchmark(logFactory.CreateLogger<StressBenchmark>(), TestKind.StressMemory),
        _ => throw new ArgumentException($"Unknown worker job kind: {kind}", nameof(kind)),
    };

    public static bool IsSupported(string kind) => kind is
        nameof(TestKind.CpuSingleThread) or nameof(TestKind.CpuMultiThread)
        or nameof(TestKind.CpuInteger) or nameof(TestKind.CpuFloatingPoint)
        or nameof(TestKind.CpuArray) or nameof(TestKind.CpuMatrix)
        or nameof(TestKind.MemoryBandwidth) or nameof(TestKind.MemoryLatency)
        or nameof(TestKind.MemoryIntegrity) or nameof(TestKind.StorageSequentialRead)
        or nameof(TestKind.StorageSequentialWrite) or nameof(TestKind.StorageRandomRead)
        or nameof(TestKind.StorageRandomWrite) or nameof(TestKind.StorageLatency)
        or nameof(TestKind.StressCpu) or nameof(TestKind.StressMemory);
}
