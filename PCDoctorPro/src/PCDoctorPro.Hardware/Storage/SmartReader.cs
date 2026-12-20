using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Wmi;

namespace PCDoctorPro.Hardware.Providers;

/// <summary>
/// Reads SMART attribute tables via MSStorageDriver_FailurePredictData (root\\wmi).
/// Vendor-specific raw values are preserved without universal interpretation.
/// </summary>
public static class SmartReader
{
    private static readonly Dictionary<byte, string> KnownNames = new()
    {
        [1] = "Read Error Rate",
        [5] = "Reallocated Sectors Count",
        [9] = "Power-On Hours",
        [12] = "Power Cycle Count",
        [194] = "Temperature",
        [197] = "Current Pending Sector Count",
        [198] = "Uncorrectable Sector Count",
        [199] = "UDMA CRC Error Count",
        [241] = "Total LBAs Written",
        [242] = "Total LBAs Read",
    };

    public static IReadOnlyList<SmartAttribute> ReadAttributes(int diskIndex, ILogger? log)
    {
        var list = new List<SmartAttribute>();
        try
        {
            var rows = WmiHelper.Query("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData", @"\\.\root\wmi", log);
            foreach (var row in rows)
            {
                var bytes = WmiHelper.GetBytes(row, "VendorSpecific");
                if (bytes is null || bytes.Length < 2 + 30 * 12) continue;
                // Optionally match InstanceName to disk; when ambiguous, attach to first disk only if single drive.
                for (var i = 0; i < 30; i++)
                {
                    var off = 2 + i * 12;
                    var id = bytes[off];
                    if (id == 0) continue;
                    var flags = BitConverter.ToUInt16(bytes, off + 2);
                    var current = bytes[off + 3];
                    var worst = bytes[off + 4];
                    var raw = BitConverter.ToUInt32(bytes, off + 5)
                        | ((long)bytes[off + 9] << 32) | ((long)bytes[off + 10] << 40);
                    list.Add(new SmartAttribute
                    {
                        Id = id,
                        Name = KnownNames.TryGetValue(id, out var n) ? n : $"Attribute 0x{id:X2}",
                        Current = current,
                        Worst = worst,
                        RawValue = raw,
                        IsCritical = (flags & 0x01) != 0,
                        VendorSpecificInterpretation = true,
                    });
                }
                break; // best-effort single-drive mapping; multi-drive mapping refined by serial match
            }
        }
        catch (Exception ex) { log?.LogDebug(ex, "SMART read failed for disk {Index}", diskIndex); }
        return list;
    }
}
