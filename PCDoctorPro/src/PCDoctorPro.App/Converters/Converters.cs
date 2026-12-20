using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using PCDoctorPro.Core.Enums;

namespace PCDoctorPro.App.Converters;

public sealed class NullToDashConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is null ? "—" : value;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NullableDoubleConverter : IValueConverter
{
    public string Format { get; set; } = "F1";
    public string Suffix { get; set; } = "";
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return "—";
        if (value is double d) return d.ToString(Format, culture) + Suffix;
        if (value is float f) return f.ToString(Format, culture) + Suffix;
        return value.ToString() ?? "—";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return "—";
        ulong b = value switch
        {
            ulong u => u,
            long l => (ulong)Math.Max(0, l),
            double d => (ulong)Math.Max(0, d),
            _ => 0,
        };
        return Core.Helpers.Formatting.Bytes(b);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SeverityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value switch
        {
            Severity.Critical => "CriticalBrush",
            Severity.Error => "BadBrush",
            Severity.Warning => "WarnBrush",
            Severity.Ok => "GoodBrush",
            OverallState.Critical => "CriticalBrush",
            OverallState.Poor => "BadBrush",
            OverallState.NeedsAttention => "WarnBrush",
            OverallState.Fair => "FairBrush",
            OverallState.Good or OverallState.Excellent => "GoodBrush",
            _ => "TextMutedBrush",
        };
        return Application.Current.TryFindResource(key) ?? Brushes.Gray;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ScoreToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double d)
            return Application.Current.TryFindResource("TextMutedBrush") ?? Brushes.Gray;
        var key = d switch
        {
            >= 90 => "GoodBrush",
            >= 80 => "GoodBrush",
            >= 70 => "FairBrush",
            >= 50 => "WarnBrush",
            >= 25 => "BadBrush",
            _ => "CriticalBrush",
        };
        return Application.Current.TryFindResource(key) ?? Brushes.Gray;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var b = value is true;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var visible = value is not null;
        if (Invert) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class TempConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is double d) return $"{d:F1} °C";
        if (value is float f) return $"{f:F1} °C";
        return "—";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
