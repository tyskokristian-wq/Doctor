using System.Globalization;

namespace PCDoctorPro.Core.Helpers;

public static class Formatting
{
    private static readonly string[] SizeSuffixes = { "B", "KB", "MB", "GB", "TB", "PB" };

    public static string Bytes(ulong bytes)
    {
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < SizeSuffixes.Length - 1) { v /= 1024; i++; }
        return v >= 100 || i == 0
            ? $"{v:F0} {SizeSuffixes[i]}"
            : $"{v:F1} {SizeSuffixes[i]}";
    }

    public static string BytesPerSecond(double bytesPerSecond)
        => Bytes((ulong)Math.Max(0, bytesPerSecond)) + "/s";

    public static string Temp(double? c)
        => c.HasValue ? $"{c.Value:F1} °C" : "—";

    public static string Percent(double? v, int digits = 0)
        => v.HasValue ? v.Value.ToString($"F{digits}", CultureInfo.InvariantCulture) + "%" : "—";

    public static string Mhz(double? mhz)
        => mhz.HasValue ? (mhz >= 1000 ? $"{mhz.Value / 1000.0:F2} GHz" : $"{mhz.Value:F0} MHz") : "—";

    public static string Watts(double? w) => w.HasValue ? $"{w.Value:F1} W" : "—";
    public static string Volts(double? v) => v.HasValue ? $"{v.Value:F3} V" : "—";
    public static string Rpm(double? rpm) => rpm.HasValue ? $"{rpm.Value:F0} RPM" : "—";

    public static string Duration(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:D2}m"
        : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes}m {t.Seconds:D2}s"
        : $"{t.TotalSeconds:F0}s";
}
