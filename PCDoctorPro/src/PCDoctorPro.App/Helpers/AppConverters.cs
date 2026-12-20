using System.Globalization;
using System.Windows;
using System.Windows.Data;
using PCDoctorPro.App.Services;

namespace PCDoctorPro.App.Helpers;

public sealed class LocConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string key)
            return Application.Current.TryFindResource(key) ?? key;
        return value;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NavWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? new GridLength(56) : new GridLength(208);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class CollapseGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? "»" : "« Collapse";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class MonStatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => (string?)Application.Current.TryFindResource(value is true ? "MonitoringOn" : "MonitoringOff") ?? "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class AdminStatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => (string?)Application.Current.TryFindResource(value is true ? "AdminYes" : "AdminNo") ?? "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class PageTitleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not PageKey key) return "";
        var res = key switch
        {
            PageKey.Dashboard => "NavDashboard", PageKey.Monitoring => "NavMonitoring",
            PageKey.Cpu => "NavCpu", PageKey.Gpu => "NavGpu", PageKey.Memory => "NavMemory",
            PageKey.Storage => "NavStorage", PageKey.Motherboard => "NavMotherboard",
            PageKey.Cooling => "NavCooling", PageKey.Power => "NavPower",
            PageKey.Battery => "NavBattery", PageKey.System => "NavSystem",
            PageKey.Testing => "NavTesting", PageKey.Stress => "NavStress",
            PageKey.Results => "NavResults", PageKey.Recommendations => "NavRecommendations",
            PageKey.History => "NavHistory", PageKey.Comparison => "NavComparison",
            PageKey.Reports => "NavReports", PageKey.Settings => "NavSettings",
            _ => "NavAbout",
        };
        return Application.Current.TryFindResource(res) ?? res;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BetterToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value switch
        {
            true => "GoodBrush",
            false => "CriticalBrush",
            _ => "TextMutedBrush",
        };
        return Application.Current.TryFindResource(key) ?? System.Windows.Media.Brushes.Gray;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
