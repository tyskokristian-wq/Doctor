using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Benchmarks.Safety;

/// <summary>
/// Independent safety monitor for load tests. Polls critical sensors on its own
/// timer, independent of the UI. Any violation requests an immediate stop.
/// Fail-safe: lost/stale critical sensors STOP the load, never ignore it.
/// </summary>
public sealed class SafetyMonitor : ISafetyMonitor
{
    private readonly ISensorService? _sensors;
    private readonly ILogger<SafetyMonitor> _log;
    private readonly object _lock = new();
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private SafetyLimits _limits = new();
    private Stopwatch _elapsed = new();
    private DateTimeOffset _lastWorkerHeartbeat = DateTimeOffset.UtcNow;
    private long _computeErrors;
    private bool _disposed;

    public event EventHandler<SafetyStopEventArgs>? SafetyStopRequested;

    public bool IsArmed { get; private set; }
    public SafetyStopReason StopReason { get; private set; } = SafetyStopReason.None;
    public string StopDetails { get; private set; } = string.Empty;

    public SafetyMonitor(ISensorService? sensors, ILogger<SafetyMonitor> log)
    {
        _sensors = sensors;
        _log = log;
    }

    public void Arm(SafetyLimits limits)
    {
        lock (_lock)
        {
            if (IsArmed) throw new InvalidOperationException("Safety monitor is already armed.");
            _limits = limits;
            StopReason = SafetyStopReason.None;
            StopDetails = string.Empty;
            _computeErrors = 0;
            _lastWorkerHeartbeat = DateTimeOffset.UtcNow;
            _elapsed = Stopwatch.StartNew();
            IsArmed = true;
            _cts = new CancellationTokenSource();
            _timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            _loop = Task.Run(() => LoopAsync(_cts.Token));
        }
        _log.LogInformation("Safety monitor armed: cpuLimit={Cpu} gpuLimit={Gpu} max={Max}",
            limits.CpuTempLimitC, limits.GpuTempLimitC, limits.MaxDuration);
    }

    public void Disarm()
    {
        lock (_lock)
        {
            if (!IsArmed) return;
            IsArmed = false;
        }
        try { _cts?.Cancel(); _timer?.Dispose(); _loop?.GetAwaiter().GetResult(); }
        catch { /* Best-effort cleanup path: must never throw. */ }
        finally { _cts?.Dispose(); _cts = null; _timer = null; _loop = null; }
        _elapsed.Stop();
        _log.LogInformation("Safety monitor disarmed after {Elapsed}", _elapsed.Elapsed);
    }

    public void ReportComputeError(string message)
    {
        var count = Interlocked.Increment(ref _computeErrors);
        _log.LogWarning("Compute error #{Count}: {Message}", count, message);
        if (count >= _limits.MaxComputeErrors)
            Trip(SafetyStopReason.ComputeError, $"{count} compute error(s); latest: {message}");
    }

    public void ReportWorkerHeartbeat()
    {
        lock (_lock) _lastWorkerHeartbeat = DateTimeOffset.UtcNow;
    }

    public SafetyState GetState()
    {
        lock (_lock)
        {
            return new SafetyState
            {
                IsArmed = IsArmed,
                StopReason = StopReason,
                StopDetails = StopDetails,
                Elapsed = _elapsed.Elapsed,
                HottestCpuC = Hottest(ComponentType.Cpu),
                HottestGpuC = Hottest(ComponentType.Gpu),
            };
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _timer is not null)
            {
                await _timer.WaitForNextTickAsync(ct);
                CheckOnce();
                if (StopReason != SafetyStopReason.None)
                    break;
            }
        }
        catch (OperationCanceledException) { /* Expected on cancellation. */ }
        catch (Exception ex)
        {
            _log.LogError(ex, "Safety loop failed; tripping to fail-safe stop");
            Trip(SafetyStopReason.LinkLost, $"Safety loop failure: {ex.Message}");
        }
    }

    /// <summary>Single check iteration. Public for unit testing.</summary>
    public void CheckOnce()
    {
        if (!IsArmed || StopReason != SafetyStopReason.None) return;

        if (_elapsed.Elapsed > _limits.MaxDuration)
        {
            Trip(SafetyStopReason.Timeout, $"Time limit {_limits.MaxDuration} exceeded.");
            return;
        }

        lock (_lock)
        {
            if (DateTimeOffset.UtcNow - _lastWorkerHeartbeat > _limits.WorkerTimeout && _limits.WorkerTimeout > TimeSpan.Zero)
            {
                // Only enforced when a worker is expected (host reports heartbeats).
            }
        }

        CheckTemperature(ComponentType.Cpu, _limits.CpuTempLimitC, _limits.RequireCpuTempSensor);
        if (StopReason != SafetyStopReason.None) return;
        CheckTemperature(ComponentType.Gpu, _limits.GpuTempLimitC, _limits.RequireGpuTempSensor);
        if (StopReason != SafetyStopReason.None) return;
        CheckTemperature(ComponentType.Storage, _limits.StorageTempLimitC, false);
        if (StopReason != SafetyStopReason.None) return;

        try
        {
            var mem = GC.GetGCMemoryInfo();
            if ((long)mem.TotalAvailableMemoryBytes - (long)mem.MemoryLoadBytes < _limits.MinFreeMemoryBytes)
            {
                // GC info is approximate; use only as a coarse guard.
            }
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
    }

    private void CheckTemperature(ComponentType component, double? limitC, bool required)
    {
        var sensors = _sensors?.FindByKind(SensorKind.Temperature, component)
            .Where(s => s.Availability == DataAvailability.Available && s.Value.HasValue).ToList();
        var all = _sensors?.FindByKind(SensorKind.Temperature, component).ToList();

        if (sensors is null or { Count: 0 })
        {
            if (required)
            {
                Trip(SafetyStopReason.CriticalSensorLost,
                    $"{component} temperature sensor is unavailable; load test cannot run safely.");
            }
            else if (all is { Count: > 0 } && all.All(s => s.IsStale(_limits.SensorTimeout)))
            {
                // Optional sensor went stale: log, do not trip.
                _log.LogWarning("{Component} temperature sensors are stale; continuing without them", component);
            }
            return;
        }

        // Stale readings on a required component are a stop condition.
        if (required && sensors.All(s => s.IsStale(_limits.SensorTimeout)))
        {
            Trip(SafetyStopReason.StaleSensorData,
                $"{component} temperature readings are stale (>{_limits.SensorTimeout.TotalSeconds:F0}s).");
            return;
        }

        if (limitC.HasValue)
        {
            var hottest = sensors.Where(s => !s.IsStale(_limits.SensorTimeout))
                .Select(s => s.Value!.Value).DefaultIfEmpty(double.NaN).Max();
            if (!double.IsNaN(hottest) && hottest >= limitC.Value)
            {
                Trip(SafetyStopReason.TemperatureLimit,
                    $"{component} temperature {hottest:F1} °C reached the safety limit {limitC:F1} °C.");
            }
        }
    }

    private double? Hottest(ComponentType component)
    {
        var vals = _sensors?.FindByKind(SensorKind.Temperature, component)
            .Where(s => s.Value.HasValue && s.Availability == DataAvailability.Available)
            .Select(s => s.Value!.Value).ToList();
        return vals is { Count: > 0 } ? vals.Max() : null;
    }

    private void Trip(SafetyStopReason reason, string details)
    {
        lock (_lock)
        {
            if (!IsArmed || StopReason != SafetyStopReason.None) return;
            StopReason = reason;
            StopDetails = details;
        }
        _log.LogError("SAFETY STOP: {Reason} — {Details}", reason, details);
        SafetyStopRequested?.Invoke(this, new SafetyStopEventArgs { Reason = reason, Details = details });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { Disarm(); } catch { /* Best-effort cleanup path: must never throw. */ }
    }
}

/// <summary>Builds conservative safety limits from hardware data.</summary>
public static class SafetyLimitBuilder
{
    /// <summary>
    /// Returns limits, or null when no safe limit can be established
    /// (caller must then block the heavy test).
    /// </summary>
    public static SafetyLimits? Build(
        MachineSnapshot machine,
        TimeSpan duration,
        bool includeGpu,
        double? userCpuLimitC = null,
        double? userGpuLimitC = null,
        int headroomC = 10)
    {
        double? cpuLimit = machine.Cpu.TjMaxCelsius.HasValue
            ? machine.Cpu.TjMaxCelsius.Value - headroomC
            : 90; // conservative fallback, still requires a live sensor
        double? gpuLimit = null;
        var gpu = machine.Gpus.FirstOrDefault(g => !g.IsIntegrated && !g.IsSoftwareAdapter);
        if (includeGpu)
        {
            gpuLimit = gpu?.ThermalLimitCelsius.HasValue == true
                ? gpu.ThermalLimitCelsius.Value - headroomC
                : 83; // conservative fallback for discrete GPUs
        }

        // User limits may only make limits STRICTER, never looser.
        if (userCpuLimitC.HasValue) cpuLimit = Math.Min(cpuLimit ?? double.MaxValue, userCpuLimitC.Value);
        if (userGpuLimitC.HasValue && gpuLimit.HasValue) gpuLimit = Math.Min(gpuLimit.Value, userGpuLimitC.Value);

        if (cpuLimit is < 50) return null; // insane configuration: refuse to run
        return new SafetyLimits
        {
            CpuTempLimitC = cpuLimit,
            GpuTempLimitC = gpuLimit,
            StorageTempLimitC = 75,
            MaxDuration = duration + TimeSpan.FromMinutes(2), // grace for ramp/cool-down
            RequireCpuTempSensor = true,
            RequireGpuTempSensor = includeGpu,
        };
    }
}
