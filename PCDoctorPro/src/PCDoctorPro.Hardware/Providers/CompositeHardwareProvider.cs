using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Hardware.Providers;

/// <summary>Merges static providers by priority and builds a machine fingerprint.</summary>
public sealed class CompositeHardwareProvider
{
    private readonly IReadOnlyList<IHardwareProvider> _providers;
    private readonly ILogger<CompositeHardwareProvider> _log;

    public CompositeHardwareProvider(IEnumerable<IHardwareProvider> providers, ILogger<CompositeHardwareProvider> log)
    {
        _providers = providers.Where(p => p.IsAvailable).OrderBy(p => p.Priority).ToList();
        _log = log;
    }

    public async Task<MachineSnapshot> BuildSnapshotAsync(CancellationToken ct = default)
    {
        var provider = _providers.FirstOrDefault()
            ?? throw new InvalidOperationException("No hardware provider available.");
        MachineSnapshot snap;
        try
        {
            var system = await provider.GetSystemInfoAsync(ct);
            var cpu = await provider.GetCpuInfoAsync(ct);
            var gpus = await provider.GetGpuInfoAsync(ct);
            var mem = await provider.GetMemoryInfoAsync(ct);
            var storage = await provider.GetStorageInfoAsync(ct);
            var board = await provider.GetMotherboardInfoAsync(ct);
            BatteryInfo? battery = null;
            try { battery = await provider.GetBatteryInfoAsync(ct); } catch (Exception ex) { _log.LogWarning(ex, "Battery provider failed"); }
            snap = new MachineSnapshot
            {
                System = system, Cpu = cpu, Gpus = gpus, Memory = mem,
                Storage = storage, Motherboard = board, Battery = battery,
            };
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Hardware snapshot failed");
            throw;
        }
        var fingerprint = Fingerprint.Of(snap);
        return snap with { HardwareFingerprint = fingerprint };
    }
}

public static class Fingerprint
{
    public static string Of(MachineSnapshot snap)
    {
        var raw = $"{snap.Cpu.Name}|{string.Join(",", snap.Gpus.Select(g => g.Name))}|{snap.Memory.TotalBytes}|{string.Join(",", snap.Storage.Select(s => s.Model + s.SizeBytes))}|{snap.Motherboard.Product}";
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..16];
    }
}
