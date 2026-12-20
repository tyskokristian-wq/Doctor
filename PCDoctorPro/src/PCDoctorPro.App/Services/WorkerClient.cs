using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Exceptions;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.App.Services;

/// <summary>
/// Host side of the isolated worker: spawns PCDoctorPro.Worker.exe inside a
/// kill-on-close Job Object, relays progress over a named pipe, kills the
/// worker on cancel / safety stop / timeout / host exit.
/// </summary>
public sealed class WorkerClient : IDisposable
{
    private readonly ILogger<WorkerClient> _log;
    private WorkerJob? _job;
    private bool _disposed;

    public WorkerClient(ILogger<WorkerClient> log) => _log = log;

    public bool IsWorkerAvailable
    {
        get
        {
            var path = WorkerPath;
            return path is not null && File.Exists(path);
        }
    }

    private string? WorkerPath
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            var exe = Path.Combine(dir, "PCDoctorPro.Worker.exe");
            if (File.Exists(exe)) return exe;
            var dll = Path.Combine(dir, "PCDoctorPro.Worker.dll");
            return File.Exists(dll) ? dll : null;
        }
    }

    public async Task<TestResultBase> RunInWorkerAsync(
        TestKind kind,
        IReadOnlyDictionary<string, string> options,
        ISafetyMonitor? safety,
        IProgress<BenchmarkProgress> progress,
        CancellationToken ct)
    {
        var workerPath = WorkerPath
            ?? throw new WorkerException("Worker executable not found next to the application.");
        var pipeName = $"pcdoc_{Guid.NewGuid():N}";
        var tempDir = Infrastructure.Storage.AppPaths.TempDirectory;
        var jobFile = Path.Combine(tempDir, $"job_{pipeName}.json");
        var resultFile = Path.Combine(tempDir, $"result_{pipeName}.json");

        var request = new
        {
            JobId = pipeName,
            BenchmarkKind = kind.ToString(),
            Options = options,
            PipeName = pipeName,
            HeartbeatMs = 1000,
            ResultFile = resultFile,
        };
        await File.WriteAllTextAsync(jobFile, JsonSerializer.Serialize(request), ct);

        _job ??= new WorkerJob("PCDoctorProWorkerJob", _log);
        using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

        var psi = workerPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? new ProcessStartInfo("dotnet", $"\"{workerPath}\" --job-file \"{jobFile}\"")
            : new ProcessStartInfo(workerPath, $"--job-file \"{jobFile}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
                throw new WorkerException("Failed to start worker process.");
            _job.Assign(process);
        }
        catch (Exception ex)
        {
            throw new WorkerException($"Cannot start worker: {ex.Message}", ex);
        }
        _log.LogInformation("Worker started (pid {Pid}) for {Kind}", process.Id, kind);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (safety is not null)
        {
            safety.SafetyStopRequested += OnSafety;
            void OnSafety(object? s, SafetyStopEventArgs e) => linked.Cancel();
            try
            {
                return await CommunicateAsync(server, process, pipeName, resultFile, progress, linked, safety);
            }
            finally
            {
                safety.SafetyStopRequested -= OnSafety;
            }
        }
        return await CommunicateAsync(server, process, pipeName, resultFile, progress, linked, safety);
    }

    private async Task<TestResultBase> CommunicateAsync(
        NamedPipeServerStream server, Process process, string pipeName, string resultFile,
        IProgress<BenchmarkProgress> progress, CancellationTokenSource linked, ISafetyMonitor? safety)
    {
        try
        {
            await server.WaitForConnectionAsync(linked.Token);
            using var reader = new StreamReader(server, leaveOpen: true);
            using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
            var lastHeartbeat = DateTime.UtcNow;
            linked.Token.Register(() =>
            {
                try { writer.WriteLine("{\"type\":\"cancel\"}"); } catch { /* Best-effort cleanup path: must never throw. */ }
            });

            while (!process.HasExited)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (DateTime.UtcNow - lastHeartbeat > TimeSpan.FromSeconds(15))
                    throw new WorkerException("Worker is unresponsive (no heartbeat for 15s).");
                var lineTask = reader.ReadLineAsync();
                var completed = await Task.WhenAny(lineTask, Task.Delay(500, linked.Token));
                if (completed != lineTask) continue;
                var line = await lineTask;
                if (line is null) break;
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : "";
                switch (type)
                {
                    case "heartbeat":
                        lastHeartbeat = DateTime.UtcNow;
                        safety?.ReportWorkerHeartbeat();
                        break;
                    case "progress":
                        progress.Report(new BenchmarkProgress
                        {
                            Fraction = root.TryGetProperty("fraction", out var f) ? f.GetDouble() : 0,
                            Phase = root.TryGetProperty("phase", out var p) ? p.GetString() ?? "" : "",
                            Detail = root.TryGetProperty("detail", out var d) ? d.GetString() : null,
                        });
                        lastHeartbeat = DateTime.UtcNow;
                        break;
                    case "done":
                        lastHeartbeat = DateTime.UtcNow;
                        break;
                }
                if (type == "done") break;
            }
        }
        catch (OperationCanceledException)
        {
            _log.LogWarning("Worker run cancelled; killing worker {Pipe}", pipeName);
            throw;
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                }
            }
            catch { /* Best-effort cleanup path: must never throw. */ }
            TryDelete(Path.Combine(Infrastructure.Storage.AppPaths.TempDirectory, $"job_{pipeName}.json"));
        }

        if (!File.Exists(resultFile))
            throw new WorkerException("Worker exited without producing a result file.");
        try
        {
            var json = await File.ReadAllTextAsync(resultFile);
            using var doc = JsonDocument.Parse(json);
            var kind = doc.RootElement.TryGetProperty("kind", out var k) ? (TestKind)k.GetInt32() : TestKind.Unknown;
            TestResultBase? result = kind switch
            {
                TestKind.CpuSingleThread or TestKind.CpuMultiThread or TestKind.CpuInteger
                or TestKind.CpuFloatingPoint or TestKind.CpuArray or TestKind.CpuMatrix or TestKind.CpuStability
                    => JsonSerializer.Deserialize<CpuTestResult>(json),
                TestKind.MemoryBandwidth or TestKind.MemoryLatency or TestKind.MemoryIntegrity
                    => JsonSerializer.Deserialize<MemoryTestResult>(json),
                TestKind.StorageSequentialRead or TestKind.StorageSequentialWrite or TestKind.StorageRandomRead
                or TestKind.StorageRandomWrite or TestKind.StorageLatency
                    => JsonSerializer.Deserialize<StorageTestResult>(json),
                TestKind.StressCpu or TestKind.StressMemory
                    => JsonSerializer.Deserialize<StressTestResult>(json),
                _ => null,
            };
            return result ?? throw new WorkerException("Worker result could not be parsed.");
        }
        finally
        {
            TryDelete(resultFile);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* Best-effort cleanup path: must never throw. */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _job?.Terminate(); _job?.Dispose(); } catch { /* Best-effort cleanup path: must never throw. */ }
    }
}
