using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Wmi;

namespace PCDoctorPro.Hardware.Providers;

/// <summary>Physical drive inventory + SMART/NVMe health. Read-only.</summary>
[SupportedOSPlatform("windows")]
public static class StorageReader
{
    public static IReadOnlyList<StorageInfo> Read(ILogger? log)
    {
        var result = new List<StorageInfo>();
        try
        {
            var drives = WmiHelper.Query(
                "SELECT Index, Model, Manufacturer, SerialNumber, FirmwareRevision, Size, InterfaceType, MediaType, Partitions FROM Win32_DiskDrive", log: log);
            var predictOk = FailurePredictStatus(log);
            var index = 0;
            foreach (var d in drives)
            {
                var model = WmiHelper.GetString(d, "Model") ?? $"Drive {index}";
                var serial = CleanSerial(WmiHelper.GetString(d, "SerialNumber"));
                var size = WmiHelper.GetUlong(d, "Size") ?? 0;
                var iface = WmiHelper.GetString(d, "InterfaceType") ?? "";
                var mediaType = ClassifyMedia(model, iface);
                var (free, logical) = LogicalSpace(index, log);
                var smartOk = predictOk.TryGetValue(index, out var ok) ? ok : null;
                var smartAttrs = SmartReader.ReadAttributes(index, log);
                result.Add(new StorageInfo
                {
                    Index = index,
                    Model = model.Trim(),
                    Manufacturer = WmiHelper.GetString(d, "Manufacturer"),
                    SerialNumber = serial,
                    Firmware = WmiHelper.GetString(d, "FirmwareRevision"),
                    MediaType = mediaType,
                    InterfaceType = iface,
                    SizeBytes = size,
                    FreeBytes = free,
                    SmartOk = smartOk,
                    ReallocatedSectors = FindRaw(smartAttrs, 5),
                    PendingSectors = FindRaw(smartAttrs, 197),
                    UncorrectableErrors = FindRaw(smartAttrs, 198),
                    PowerOnCount = FindRaw(smartAttrs, 12),
                    Attributes = smartAttrs,
                    LogicalDrives = logical,
                });
                index++;
            }
        }
        catch (Exception ex)
        {
            log?.LogWarning(ex, "Storage inventory failed");
        }
        return result;
    }

    private static Dictionary<int, bool?> FailurePredictStatus(ILogger? log)
    {
        var map = new Dictionary<int, bool?>();
        try
        {
            var rows = WmiHelper.Query("SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus", @"\\.\root\wmi", log);
            foreach (var row in rows)
            {
                var inst = WmiHelper.GetString(row, "InstanceName") ?? "";
                var idx = ParseDiskIndex(inst);
                var fail = WmiHelper.GetBool(row, "PredictFailure");
                if (idx.HasValue && fail.HasValue) map[idx.Value] = !fail.Value;
            }
        }
        catch (Exception ex) { log?.LogDebug(ex, "FailurePredictStatus unavailable"); }
        return map;
    }

    private static int? ParseDiskIndex(string instanceName)
    {
        // Typical: "SCSI\\Disk&Ven_...\\4&abcd&0&000000" — index match is best-effort.
        // Fall back: search trailing digits.
        var digits = new string(instanceName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return int.TryParse(digits, out var n) ? n : null;
    }

    private static long? FindRaw(IReadOnlyList<SmartAttribute> attrs, byte id)
        => attrs.FirstOrDefault(a => a.Id == id)?.RawValue;

    private static StorageMediaType ClassifyMedia(string model, string iface)
    {
        var m = model.ToLowerInvariant();
        if (m.Contains("nvme") || iface.Contains("NVMe", StringComparison.OrdinalIgnoreCase)) return StorageMediaType.NvmeSsd;
        if (m.Contains("ssd") || m.Contains("solid state")) return StorageMediaType.SataSsd;
        if (iface.Contains("USB", StringComparison.OrdinalIgnoreCase)) return StorageMediaType.Usb;
        if (iface.Contains("IDE", StringComparison.OrdinalIgnoreCase) || iface.Contains("SATA", StringComparison.OrdinalIgnoreCase))
            return StorageMediaType.Hdd; // refined by SMART rotation rate when available
        return StorageMediaType.Unknown;
    }

    private static (ulong free, IReadOnlyList<string> logical) LogicalSpace(int diskIndex, ILogger? log)
    {
        ulong free = 0;
        var names = new List<string>();
        try
        {
            var parts = WmiHelper.Query(
                $"ASSOCIATORS OF {{Win32_DiskDrive.DeviceID='\\\\\\\\.\\\\PHYSICALDRIVE{diskIndex}'}} WHERE AssocClass = Win32_DiskDriveToDiskPartition", log: log);
            foreach (var part in parts)
            {
                var deviceId = WmiHelper.GetString(part, "DeviceID");
                if (deviceId is null) continue;
                var logicals = WmiHelper.Query(
                    $"ASSOCIATORS OF {{Win32_DiskPartition.DeviceID='{deviceId}'}} WHERE AssocClass = Win32_LogicalDiskToPartition", log: log);
                foreach (var l in logicals)
                {
                    var name = WmiHelper.GetString(l, "DeviceID");
                    var freeBytes = WmiHelper.GetUlong(l, "FreeSpace") ?? 0;
                    if (name is not null) names.Add(name);
                    free += freeBytes;
                }
            }
        }
        catch (Exception ex) { log?.LogDebug(ex, "Logical disk mapping failed for disk {Index}", diskIndex); }
        return (free, names);
    }

    private static string? CleanSerial(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return s.Trim();
    }
}
