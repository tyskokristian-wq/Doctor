using System.Runtime.Versioning;
using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Constants;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Hardware.Sensors;

/// <summary>
/// Live sensor polling based on LibreHardwareMonitor.
/// Polling runs on a background timer; UI only reads snapshots.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class LibreSensorService : ISensorService
{
    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);
        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (var sub in hardware.SubHardware)
                sub.Accept(this);
        }
        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }

    private readonly ILogger<LibreSensorService> _log;
    private readonly Computer _computer;
    private readonly UpdateVisitor _visitor = new();
    private readonly Dictionary<string, SensorReading> _sensors = new();
    private readonly object _lock = new();
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _disposed;

    public event EventHandler<SensorUpdatedEventArgs>? SensorsUpdated;

    public IReadOnlyList<SensorReading> Sensors
    {
        get { lock (_lock) return _sensors.Values.ToList(); }
    }

    public bool IsRunning => _loop is { IsCompleted: false };
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public int HardwareCount { get; private set; }
    public string? LastError { get; private set; }

    public LibreSensorService(ILogger<LibreSensorService> log)
    {
        _log = log;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsNetworkEnabled = true,
            IsStorageEnabled = true,
            IsBatteryEnabled = true,
            IsPsuEnabled = true,
        };
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        if (IsRunning) return Task.CompletedTask;
        try
        {
            _computer.Open();
            _computer.Accept(_visitor);
            RebuildSensorList();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _log.LogError(ex, "LibreHardwareMonitor failed to open. Some sensors will be unavailable.");
        }
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _timer = new PeriodicTimer(PollInterval);
        _loop = Task.Run(() => LoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        try
        {
            if (_cts is not null) await _cts.CancelAsync();
            _timer?.Dispose();
            if (_loop is not null)
                try { await _loop; } catch (OperationCanceledException) { /* Expected on cancellation. */ }
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
        finally
        {
            _loop = null;
            _timer = null;
            _cts?.Dispose();
            _cts = null;
        }
    }

    public Task RefreshOnceAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();
        try
        {
            _computer.Accept(_visitor);
            PollValues();
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _log.LogWarning(ex, "Sensor refresh failed");
        }
        return Task.CompletedTask;
    }

    public SensorReading? Find(string sensorId)
    {
        lock (_lock) return _sensors.TryGetValue(sensorId, out var s) ? s : null;
    }

    public IReadOnlyList<SensorReading> FindByKind(SensorKind kind, ComponentType? component = null)
    {
        lock (_lock)
            return _sensors.Values
                .Where(s => s.Descriptor.Kind == kind && (component == null || s.Descriptor.Component == component))
                .ToList();
    }

    public void ResetMinMax()
    {
        lock (_lock)
            foreach (var s in _sensors.Values) s.ResetStatistics();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_timer is null || _timer.Period != PollInterval)
                {
                    _timer?.Dispose();
                    _timer = new PeriodicTimer(PollInterval);
                }
                await _timer.WaitForNextTickAsync(ct);
                await RefreshOnceAsync(ct);
                SensorsUpdated?.Invoke(this, new SensorUpdatedEventArgs
                {
                    UpdatedCount = Sensors.Count,
                    TimestampUtc = DateTimeOffset.UtcNow
                });
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                LastError = ex.Message;
                _log.LogWarning(ex, "Sensor loop iteration failed");
            }
        }
    }

    private void RebuildSensorList()
    {
        lock (_lock) _sensors.Clear();
        var count = 0;
        try
        {
            foreach (var hw in _computer.Hardware)
                RegisterHardware(hw, ref count);
            HardwareCount = count;
            _log.LogInformation("Detected {Sensors} sensors on {Hardware} hardware nodes", _sensors.Count, count);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _log.LogWarning(ex, "Sensor enumeration failed");
        }
    }

    private void RegisterHardware(IHardware hardware, ref int count)
    {
        count++;
        var (component, compIndex) = MapHardware(hardware);
        foreach (var sensor in hardware.Sensors)
            RegisterSensor(hardware, sensor, component, compIndex);
        foreach (var sub in hardware.SubHardware)
            RegisterHardware(sub, ref count);
    }

    private void RegisterSensor(IHardware hardware, ISensor sensor, ComponentType component, int compIndex)
    {
        var kind = MapSensorKind(sensor.SensorType);
        var id = $"{component}:{compIndex}:{sensor.SensorType}:{sensor.Identifier}";
        var descriptor = new SensorDescriptor
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(sensor.Name) ? sensor.SensorType.ToString() : sensor.Name,
            Component = component,
            ComponentName = hardware.Name,
            ComponentIndex = compIndex,
            Kind = kind,
            Unit = UnitFor(sensor.SensorType),
            Source = SensorSources.LibreHardwareMonitor,
        };
        lock (_lock)
        {
            if (!_sensors.ContainsKey(id))
                _sensors[id] = new SensorReading(descriptor);
        }
    }

    private void PollValues()
    {
        var seen = new HashSet<string>();
        foreach (var hw in _computer.Hardware)
            PollHardware(hw, seen);
        // Mark disappeared sensors stale (do not delete: UI keeps history + status).
        lock (_lock)
        {
            foreach (var (id, reading) in _sensors)
                if (!seen.Contains(id) && reading.Availability == DataAvailability.Available)
                    reading.Update(null, DataAvailability.Stale);
        }
    }

    private void PollHardware(IHardware hardware, HashSet<string> seen)
    {
        var (component, compIndex) = MapHardware(hardware);
        foreach (var sensor in hardware.Sensors)
        {
            var id = $"{component}:{compIndex}:{sensor.SensorType}:{sensor.Identifier}";
            seen.Add(id);
            SensorReading? reading;
            lock (_lock) _sensors.TryGetValue(id, out reading);
            if (reading is null)
            {
                RegisterSensor(hardware, sensor, component, compIndex);
                lock (_lock) _sensors.TryGetValue(id, out reading);
                if (reading is null) continue;
            }
            var value = sensor.Value.HasValue ? (double?)sensor.Value.Value : null;
            if (value.HasValue) value = Sanitize(component, MapSensorKind(sensor.SensorType), value.Value);
            reading.Update(value, value.HasValue ? DataAvailability.Available : DataAvailability.NoSensor);
        }
        foreach (var sub in hardware.SubHardware)
            PollHardware(sub, seen);
    }

    private static double? Sanitize(ComponentType component, SensorKind kind, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return null;
        return kind switch
        {
            // Never surface physically impossible values as real data.
            SensorKind.Temperature when value is < -60 or > 130 => null,
            SensorKind.FanSpeed when value is < 0 or > 30000 => null,
            SensorKind.Load when value is < 0 or > 105 => Math.Clamp(value, 0, 100),
            SensorKind.FanControl when value is < 0 or > 100 => Math.Clamp(value, 0, 100),
            SensorKind.Voltage when value is < 0 or > 20 => null,
            SensorKind.Power when value is < 0 or > 2000 => null,
            SensorKind.Clock or SensorKind.Frequency when value is < 0 or > 20000 => null,
            _ => value
        };
    }

    private static readonly Dictionary<string, int> HardwareCounters = new();

    private static (ComponentType, int) MapHardware(IHardware hardware)
    {
        var component = hardware.HardwareType switch
        {
            HardwareType.Cpu => ComponentType.Cpu,
            HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => ComponentType.Gpu,
            HardwareType.Memory => ComponentType.Memory,
            HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => ComponentType.Motherboard,
            HardwareType.Storage => ComponentType.Storage,
            HardwareType.Battery => ComponentType.Battery,
            HardwareType.Psu => ComponentType.PowerSupply,
            HardwareType.Network => ComponentType.Network,
            HardwareType.Cooler => ComponentType.Cooling,
            _ => ComponentType.Unknown,
        };
        var key = hardware.HardwareType + ":" + hardware.Name;
        if (!HardwareCounters.TryGetValue(key, out var idx))
        {
            idx = HardwareCounters.Count(kv => kv.Key.StartsWith(hardware.HardwareType.ToString()));
            HardwareCounters[key] = idx;
        }
        return (component, idx);
    }

    private static SensorKind MapSensorKind(SensorType type) => type switch
    {
        SensorType.Temperature => SensorKind.Temperature,
        SensorType.Load => SensorKind.Load,
        SensorType.Clock => SensorKind.Clock,
        SensorType.Voltage => SensorKind.Voltage,
        SensorType.Power => SensorKind.Power,
        SensorType.Current => SensorKind.Current,
        SensorType.Fan => SensorKind.FanSpeed,
        SensorType.Control => SensorKind.FanControl,
        SensorType.Level => SensorKind.Level,
        SensorType.Data => SensorKind.DataSize,
        SensorType.Throughput => SensorKind.DataRate,
        SensorType.Frequency => SensorKind.Frequency,
        SensorType.TimeSpan => SensorKind.Latency,
        _ => SensorKind.Unknown,
    };

    private static string UnitFor(SensorType type) => type switch
    {
        SensorType.Temperature => "°C",
        SensorType.Load or SensorType.Control or SensorType.Level => "%",
        SensorType.Clock or SensorType.Frequency => "MHz",
        SensorType.Voltage => "V",
        SensorType.Power => "W",
        SensorType.Current => "A",
        SensorType.Fan => "RPM",
        SensorType.Data => "GB",
        SensorType.Throughput => "MB/s",
        SensorType.TimeSpan => "ms",
        _ => ""
    };

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* Best-effort cleanup path: must never throw. */ }
        try { _computer.Close(); } catch { /* Best-effort cleanup path: must never throw. */ }
    }
}
