using Microsoft.Extensions.Logging.Abstractions;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Hardware.Sensors;

namespace PCDoctorPro.HardwareTests;

/// <summary>
/// Live hardware smoke tests. These query REAL hardware and are excluded from
/// normal CI: run explicitly with --filter "Category=LiveHardware" on a
/// physical Windows machine. They must never fail the build on VMs without
/// sensors — assertions only check graceful degradation.
/// </summary>
[Trait("Category", "LiveHardware")]
public sealed class LiveHardwareTests
{
    [Fact]
    public async Task WmiProvider_DoesNotThrow()
    {
        if (!OperatingSystem.IsWindows()) return;
        var provider = new WmiHardwareProvider(NullLogger<WmiHardwareProvider>.Instance);
        var cpu = await provider.GetCpuInfoAsync();
        Assert.NotNull(cpu.Name);
        var gpus = await provider.GetGpuInfoAsync();
        Assert.NotNull(gpus);
        var mem = await provider.GetMemoryInfoAsync();
        Assert.True(mem.TotalBytes >= 0);
        var storage = await provider.GetStorageInfoAsync();
        Assert.NotNull(storage);
        var board = await provider.GetMotherboardInfoAsync();
        Assert.NotNull(board);
        // Battery may be absent (desktop) — must return null or Present=false, never throw.
        _ = await provider.GetBatteryInfoAsync();
    }

    [Fact]
    public async Task SensorService_StartsAndStops()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var svc = new LibreSensorService(NullLogger<LibreSensorService>.Instance);
        await svc.StartAsync();
        await Task.Delay(1500);
        _ = svc.Sensors; // may be empty on VMs — that is a valid result
        await svc.StopAsync();
    }
}
