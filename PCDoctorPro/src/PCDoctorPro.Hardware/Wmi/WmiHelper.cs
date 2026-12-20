using System.Management;
using Microsoft.Extensions.Logging;

namespace PCDoctorPro.Hardware.Wmi;

/// <summary>Safe WMI query helpers. Every query is isolated: one failure never breaks the rest.</summary>
public static class WmiHelper
{
    public static IReadOnlyList<Dictionary<string, object?>> Query(
        string wql, string scope = @"\\.\root\cimv2", ILogger? log = null, TimeSpan? timeout = null)
    {
        var result = new List<Dictionary<string, object?>>();
        try
        {
            var options = new EnumerationOptions { Timeout = timeout ?? TimeSpan.FromSeconds(15) };
            using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), options);
            using var collection = searcher.Get();
            foreach (ManagementBaseObject mo in collection)
            {
                var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (PropertyData p in mo.Properties)
                {
                    try { dict[p.Name] = p.Value; }
                    catch { dict[p.Name] = null; }
                }
                result.Add(dict);
                mo.Dispose();
            }
        }
        catch (Exception ex)
        {
            log?.LogWarning(ex, "WMI query failed: {Query} scope {Scope}", wql, scope);
        }
        return result;
    }

    public static string? GetString(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        if (v is string s) return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        if (v is string[] arr) return arr.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim();
        return v.ToString()?.Trim();
    }

    public static ulong? GetUlong(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try { return Convert.ToUInt64(v); } catch { return null; }
    }

    public static long? GetLong(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try { return Convert.ToInt64(v); } catch { return null; }
    }

    public static uint? GetUint(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try { return Convert.ToUInt32(v); } catch { return null; }
    }

    public static ushort? GetUshort(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try { return Convert.ToUInt16(v); } catch { return null; }
    }

    public static bool? GetBool(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try { return Convert.ToBoolean(v); } catch { return null; }
    }

    public static DateTime? GetDate(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v) || v is null) return null;
        try
        {
            if (v is string s && !string.IsNullOrWhiteSpace(s))
                return ManagementDateTimeConverter.ToDateTime(s);
            return null;
        }
        catch { return null; }
    }

    public static byte[]? GetBytes(IReadOnlyDictionary<string, object?> row, string name)
    {
        if (!row.TryGetValue(name, out var v)) return null;
        return v switch
        {
            byte[] b => b,
            ushort[] u16 => u16.SelectMany(BitConverter.GetBytes).ToArray(),
            _ => null
        };
    }
}
