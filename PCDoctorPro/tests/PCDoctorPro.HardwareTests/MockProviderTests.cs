using PCDoctorPro.Core.Enums;
using PCDoctorPro.Hardware.Providers;

namespace PCDoctorPro.HardwareTests;

/// <summary>
/// Mock provider scenario tests. Run on any OS; they validate the demo/test
/// data layer, not physical hardware.
/// </summary>
[Trait("Category", "Safe")]
public sealed class MockProviderTests
{
    [Theory]
    [InlineData(MockHardwareProvider.Scenario.HealthyDesktop)]
    [InlineData(MockHardwareProvider.Scenario.CpuOverheat)]
    [InlineData(MockHardwareProvider.Scenario.GpuOverheat)]
    [InlineData(MockHardwareProvider.Scenario.MemoryErrors)]
    [InlineData(MockHardwareProvider.Scenario.WornSsd)]
    [InlineData(MockHardwareProvider.Scenario.CriticalSmart)]
    [InlineData(MockHardwareProvider.Scenario.NoAdmin)]
    [InlineData(MockHardwareProvider.Scenario.NoDiscreteGpu)]
    [InlineData(MockHardwareProvider.Scenario.MultiGpu)]
    [InlineData(MockHardwareProvider.Scenario.LaptopWornBattery)]
    [InlineData(MockHardwareProvider.Scenario.SensorLoss)]
    public async Task AllScenarios_ProduceCoherentInventory(MockHardwareProvider.Scenario scenario)
    {
        var mock = new MockHardwareProvider { ActiveScenario = scenario };
        var system = await mock.GetSystemInfoAsync();
        var cpu = await mock.GetCpuInfoAsync();
        var gpus = await mock.GetGpuInfoAsync();
        var mem = await mock.GetMemoryInfoAsync();
        var storage = await mock.GetStorageInfoAsync();
        var board = await mock.GetMotherboardInfoAsync();
        var battery = await mock.GetBatteryInfoAsync();

        Assert.False(string.IsNullOrWhiteSpace(cpu.Name));
        Assert.True(cpu.PhysicalCores > 0);
        Assert.NotEmpty(gpus);
        Assert.True(mem.TotalBytes > 0);
        Assert.NotEmpty(storage);
        Assert.False(string.IsNullOrWhiteSpace(board.Product));
        Assert.NotNull(battery);
        _ = system;
    }

    [Fact]
    public async Task NoSensorsScenario_ReturnsEmptySensors()
    {
        var mock = new MockHardwareProvider { ActiveScenario = MockHardwareProvider.Scenario.NoSensors };
        Assert.Empty(mock.BuildMockSensors());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task CpuOverheatScenario_HasHotCpu()
    {
        var mock = new MockHardwareProvider { ActiveScenario = MockHardwareProvider.Scenario.CpuOverheat };
        var sensors = mock.BuildMockSensors();
        var cpu = sensors.First(s => s.Component == ComponentType.Cpu && s.Descriptor.Kind == SensorKind.Temperature);
        Assert.True(cpu.Value > 90);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task WornBatteryScenario_HasWear()
    {
        var mock = new MockHardwareProvider { ActiveScenario = MockHardwareProvider.Scenario.LaptopWornBattery };
        var battery = await mock.GetBatteryInfoAsync();
        Assert.True(battery!.Present);
        Assert.True(battery.WearPercent > 25);
    }

    [Fact]
    public async Task CriticalSmartScenario_HasWarnings()
    {
        var mock = new MockHardwareProvider { ActiveScenario = MockHardwareProvider.Scenario.CriticalSmart };
        var storage = await mock.GetStorageInfoAsync();
        Assert.False(storage[0].SmartOk);
        Assert.NotEmpty(storage[0].CriticalWarnings);
    }

    [Fact]
    public async Task MultiGpuScenario_HasTwoAdapters()
    {
        var mock = new MockHardwareProvider { ActiveScenario = MockHardwareProvider.Scenario.MultiGpu };
        var gpus = await mock.GetGpuInfoAsync();
        Assert.Equal(2, gpus.Count);
    }
}
