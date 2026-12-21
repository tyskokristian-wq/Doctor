using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using PCDoctor.Core.Models;

namespace PCDoctor.Helpers;

public static class Palette
{
    public static readonly SolidColorBrush Excellent = Freeze(Color.FromRgb(0x3F, 0xB9, 0x50));
    public static readonly SolidColorBrush Good = Freeze(Color.FromRgb(0x7C, 0xC2, 0x4A));
    public static readonly SolidColorBrush Fair = Freeze(Color.FromRgb(0xD2, 0xA8, 0x22));
    public static readonly SolidColorBrush Poor = Freeze(Color.FromRgb(0xF0, 0x88, 0x3E));
    public static readonly SolidColorBrush Critical = Freeze(Color.FromRgb(0xF8, 0x51, 0x49));
    public static readonly SolidColorBrush Unknown = Freeze(Color.FromRgb(0x8B, 0x94, 0x9E));
    public static readonly SolidColorBrush Accent = Freeze(Color.FromRgb(0x0A, 0x84, 0xFF));

    public static SolidColorBrush ForGrade(Grade g) => g switch
    {
        Grade.Excellent => Excellent,
        Grade.Good => Good,
        Grade.Fair => Fair,
        Grade.Poor => Poor,
        Grade.Critical => Critical,
        _ => Unknown,
    };

    /// <summary>Цвет температуры: зелёный → жёлтый → красный.</summary>
    public static SolidColorBrush ForTemp(double? t, double warn = 75, double hot = 85) =>
        t == null ? Unknown : t < warn - 10 ? Excellent : t < warn ? Good : t < hot ? Fair : Critical;

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

public sealed class GradeToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Grade g ? Palette.ForGrade(g) : Palette.Unknown;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool v && v;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value == null || value is string s && s.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => !(value is bool b && b);
}

/// <summary>Положительная разница — зелёный, отрицательная — красный (параметр "invert" — наоборот, для температур).</summary>
public sealed class DeltaBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double d || double.IsNaN(d) || Math.Abs(d) < 0.5) return Palette.Unknown;
        bool invert = parameter as string == "invert";
        bool good = invert ? d < 0 : d > 0;
        return good ? Palette.Excellent : Palette.Critical;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class NotEmptyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value != null && !(value is string s && s.Length == 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
