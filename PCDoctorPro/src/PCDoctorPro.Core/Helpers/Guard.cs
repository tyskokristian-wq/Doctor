namespace PCDoctorPro.Core.Helpers;

public static class Guard
{
    public static double? ClampScore(double? v)
        => v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value)
            ? Math.Clamp(v.Value, 0, 100)
            : null;

    public static bool IsPlausibleTemp(double c) => c is > -60 and < 130;
    public static bool IsPlausiblePercent(double v) => v is >= 0 and <= 100.5;

    public static string NormalizeModel(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return string.Empty;
        var chars = model.Trim().ToLowerInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c == ' ' || c is '-' or '+' or '.')
            .ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string MaskSerial(string? serial)
    {
        if (string.IsNullOrEmpty(serial)) return "—";
        if (serial.Length <= 4) return "••••";
        return new string('•', serial.Length - 4) + serial[^4..];
    }
}
