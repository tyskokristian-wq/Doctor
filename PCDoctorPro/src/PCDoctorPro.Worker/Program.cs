// PCDoctorPro.Worker — isolated load process.
//
// The worker runs heavy CPU/RAM/storage jobs OUTSIDE the UI process so a
// crash/hang of the load never takes down the application. The host:
//  - starts the worker inside a kill-on-close Job Object,
//  - watches heartbeats over a named pipe (hang => kill),
//  - kills the worker on test cancel, safety stop, or host exit.
//
// Protocol: host passes --job-file <path> with a WorkerJobRequest JSON.
// Worker connects to the named pipe and emits line-delimited WorkerMessage JSON.
// Final TestResultBase is serialized to ResultFile.

using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Worker.Jobs;
using PCDoctorPro.Worker.Protocol;

var jobFile = Arg(args, "--job-file");
if (string.IsNullOrEmpty(jobFile) || !File.Exists(jobFile))
{
    Console.Error.WriteLine("Usage: PCDoctorPro.Worker --job-file <path>");
    return 2;
}

using var logFactory = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Information));
var log = logFactory.CreateLogger("Worker");

WorkerJobRequest request;
try
{
    var json = await File.ReadAllTextAsync(jobFile);
    request = JsonSerializer.Deserialize<WorkerJobRequest>(json)
        ?? throw new InvalidDataException("Empty job file.");
}
catch (Exception ex)
{
    log.LogError(ex, "Cannot read job file");
    return 3;
}

if (!WorkerJobs.IsSupported(request.BenchmarkKind))
{
    log.LogError("Unsupported job kind: {Kind}", request.BenchmarkKind);
    return 4;
}

log.LogInformation("Worker starting job {Job} kind {Kind}", request.JobId, request.BenchmarkKind);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

try
{
    using var pipe = new NamedPipeClientStream(".", request.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
    await pipe.ConnectAsync(5000, cts.Token);
    using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
    using var reader = new StreamReader(pipe, leaveOpen: true);

    using var sendGate = new SemaphoreSlim(1, 1);
    async Task Send(WorkerMessage msg)
    {
        await sendGate.WaitAsync();
        try { await writer.WriteLineAsync(msg.ToJson()); } catch { /* Best-effort cleanup path: must never throw. */ }
        finally { sendGate.Release(); }
    }

    // Heartbeat loop.
    var heartbeatTask = Task.Run(async () =>
    {
        try
        {
            while (!cts.Token.IsCancellationRequested)
            {
                await Send(new WorkerMessage { Type = "heartbeat" });
                await Task.Delay(request.HeartbeatMs, cts.Token);
            }
        }
        catch (OperationCanceledException) { /* Expected on cancellation. */ }
        catch { await cts.CancelAsync(); } // pipe broken => host gone => stop load
    });

    // Dedicated cancel-watch reader (blocks on ReadLine; host close => null => stop).
    var cancelTask = Task.Run(async () =>
    {
        try
        {
            while (!cts.Token.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync();
                if (line is null) { await cts.CancelAsync(); break; } // host gone
                var msg = WorkerMessage.FromJson(line);
                if (msg?.Type == "cancel")
                {
                    log.LogWarning("Cancel received from host");
                    await cts.CancelAsync();
                    break;
                }
            }
        }
        catch (OperationCanceledException) { /* Expected on cancellation. */ }
        catch { try { await cts.CancelAsync(); } catch { /* Best-effort cleanup path: must never throw. */ } }
    });

    var benchmark = WorkerJobs.Create(request.BenchmarkKind, logFactory);
    var context = new BenchmarkContext
    {
        Machine = new MachineSnapshot(),
        WorkingDirectory = Path.GetTempPath(),
        Options = request.Options,
    };
    var progress = new Progress<BenchmarkProgress>(p =>
        Send(new WorkerMessage { Type = "progress", Fraction = p.Fraction, Phase = p.Phase, Detail = p.Detail }).GetAwaiter().GetResult());

    TestResultBase result;
    try
    {
        result = await benchmark.RunAsync(context, progress, cts.Token);
    }
    catch (OperationCanceledException)
    {
        result = new CpuTestResult
        {
            Kind = benchmark.Kind, Name = benchmark.Name, AlgorithmVersion = benchmark.AlgorithmVersion,
            Status = TestStatus.Cancelled, StartedAtUtc = DateTimeOffset.UtcNow,
            FinishedAtUtc = DateTimeOffset.UtcNow, ErrorMessage = "Cancelled by host.",
        };
    }

    var options = new JsonSerializerOptions { WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    var payload = JsonSerializer.Serialize(result, result.GetType(), options);
    await File.WriteAllTextAsync(request.ResultFile, payload, cts.Token);
    await Send(new WorkerMessage { Type = "done", Fraction = 1, Phase = "Done", Payload = request.ResultFile });
    await cts.CancelAsync();
    try { await heartbeatTask; } catch { /* Best-effort cleanup path: must never throw. */ }
    try { await cancelTask; } catch { /* Best-effort cleanup path: must never throw. */ }
    log.LogInformation("Worker job {Job} finished: {Status}", request.JobId, result.Status);
    return result.Status is TestStatus.Completed or TestStatus.CompletedWithWarnings ? 0 : 1;
}
catch (Exception ex)
{
    log.LogError(ex, "Worker failed");
    return 5;
}

static string? Arg(string[] args, string name)
{
    for (var i = 0; i + 1 < args.Length; i++)
        if (args[i] == name) return args[i + 1];
    return null;
}
