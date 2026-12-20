using Microsoft.Extensions.Logging.Abstractions;
using PCDoctorPro.Benchmarks.Safety;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.IntegrationTests;

file sealed class FakeSensors : ISensorService
{
    private readonly List<SensorReading> _list = new();
    public event EventHandler<SensorUpdatedEventArgs>? SensorsUpdated;
    public IReadOnlyList<SensorReading> Sensors => _list;
    public bool IsRunning => true;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public SensorReading Add(ComponentType c, SensorKind k, double? value, TimeSpan? age = null)
    {
        var r = new SensorReading(new SensorDescriptor
        {
            Id = Guid.NewGuid().ToString("N"), Name = $"{c}-{k}", Component = c,
            ComponentName = c.ToString(), Kind = k, Unit = "", Source = "test",
        });
        r.Update(value, value.HasValue ? DataAvailability.Available : DataAvailability.NoSensor,
            DateTimeOffset.UtcNow - (age ?? TimeSpan.Zero));
        _list.Add(r);
        return r;
    }

    public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task StopAsync() => Task.CompletedTask;
    public Task RefreshOnceAsync(CancellationToken ct = default) => Task.CompletedTask;
    public SensorReading? Find(string sensorId) => _list.FirstOrDefault(s => s.Descriptor.Id == sensorId);
    public IReadOnlyList<SensorReading> FindByKind(SensorKind kind, ComponentType? component = null)
        => _list.Where(s => s.Descriptor.Kind == kind && (component == null || s.Descriptor.Component == component)).ToList();
    public void ResetMinMax() { }
    public void Dispose() { }
}

/// <summary>
/// Safety monitor tests. No real load is ever started here — only the
/// protection logic is exercised with fake sensors.
/// </summary>
[Trait("Category", "Safe")]
public sealed class SafetyTests
{
    [Fact]
    public void Trips_OnTemperatureLimit()
    {
        var sensors = new FakeSensors();
        sensors.Add(ComponentType.Cpu, SensorKind.Temperature, 95);
        using var mon = new SafetyMonitor(sensors, NullLogger<SafetyMonitor>.Instance);
        SafetyStopReason? reason = null;
        mon.SafetyStopRequested += (_, e) => reason = e.Reason;
        mon.Arm(new SafetyLimits { CpuTempLimitC = 90, MaxDuration = TimeSpan.FromMinutes(5) });
        mon.CheckOnce();
        Assert.Equal(SafetyStopReason.TemperatureLimit, reason);
        Assert.Equal(SafetyStopReason.TemperatureLimit, mon.StopReason);
        mon.Disarm();
    }

    [Fact]
    public void Trips_WhenRequiredSensorMissing()
    {
        var sensors = new FakeSensors(); // no CPU temp at all
        using var mon = new SafetyMonitor(sensors, NullLogger<SafetyMonitor>.Instance);
        mon.Arm(new SafetyLimits { CpuTempLimitC = 90, RequireCpuTempSensor = true, MaxDuration = TimeSpan.FromMinutes(1) });
        mon.CheckOnce();
        Assert.Equal(SafetyStopReason.CriticalSensorLost, mon.StopReason);
        mon.Disarm();
    }

    [Fact]
    public void Trips_OnStaleRequiredSensor()
    {
        var sensors = new FakeSensors();
        sensors.Add(ComponentType.Cpu, SensorKind.Temperature, 60, age: TimeSpan.FromMinutes(5));
        using var mon = new SafetyMonitor(sensors, NullLogger<SafetyMonitor>.Instance);
        mon.Arm(new SafetyLimits
        {
            CpuTempLimitC = 90, RequireCpuTempSensor = true,
            SensorTimeout = TimeSpan.FromSeconds(10), MaxDuration = TimeSpan.FromMinutes(1),
        });
        mon.CheckOnce();
        Assert.Equal(SafetyStopReason.StaleSensorData, mon.StopReason);
        mon.Disarm();
    }

    [Fact]
    public void Trips_OnComputeErrors()
    {
        var sensors = new FakeSensors();
        sensors.Add(ComponentType.Cpu, SensorKind.Temperature, 50);
        using var mon = new SafetyMonitor(sensors, NullLogger<SafetyMonitor>.Instance);
        mon.Arm(new SafetyLimits { CpuTempLimitC = 90, MaxComputeErrors = 2, RequireCpuTempSensor = false, MaxDuration = TimeSpan.FromMinutes(1) });
        mon.ReportComputeError("e1");
        Assert.Equal(SafetyStopReason.None, mon.StopReason);
        mon.ReportComputeError("e2");
        Assert.Equal(SafetyStopReason.ComputeError, mon.StopReason);
        mon.Disarm();
    }

    [Fact]
    public void Trips_OnTimeout()
    {
        var sensors = new FakeSensors();
        sensors.Add(ComponentType.Cpu, SensorKind.Temperature, 50);
        using var mon = new SafetyMonitor(sensors, NullLogger<SafetyMonitor>.Instance);
        mon.Arm(new SafetyLimits { CpuTempLimitC = 90, RequireCpuTempSensor = false, MaxDuration = TimeSpan.FromMilliseconds(50) });
        Thread.Sleep(150);
        mon.CheckOnce();
        Assert.Equal(SafetyStopReason.Timeout, mon.StopReason);
        mon.Disarm();
    }

    [Fact]
    public void StaysArmed_WhenAllOk()
    {
        var sensors = new FakeSensors();
        sensors.Add(ComponentType.Cpu, SensorKind.Temperature, 55);
        using var mon = new SafetyMonitor(sensors, NullLogger<SafetyMonitor>.Instance);
        mon.Arm(new SafetyLimits { CpuTempLimitC = 90, RequireCpuTempSensor = true, MaxDuration = TimeSpan.FromMinutes(5) });
        mon.CheckOnce();
        Assert.Equal(SafetyStopReason.None, mon.StopReason);
        Assert.True(mon.IsArmed);
        mon.Disarm();
        Assert.False(mon.IsArmed);
    }

    [Fact]
    public void LimitBuilder_UserLimitsOnlyStricter()
    {
        var machine = new MachineSnapshot
        {
            Cpu = new CpuInfo { TjMaxCelsius = 100 },
        };
        var loose = SafetyLimitBuilder.Build(machine, TimeSpan.FromMinutes(5), false, userCpuLimitC: 99);
        Assert.NotNull(loose);
        Assert.Equal(90, loose!.CpuTempLimitC); // TjMax-10 wins over looser user value
        var strict = SafetyLimitBuilder.Build(machine, TimeSpan.FromMinutes(5), false, userCpuLimitC: 70);
        Assert.Equal(70, strict!.CpuTempLimitC);
    }
}
