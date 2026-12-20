using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class NavItem : ObservableObject
{
    public PageKey Key { get; init; }
    public string TitleKey { get; init; } = "";
    public string Glyph { get; init; } = "";
    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly NavigationService _navigation;
    private readonly MachineState _machine;
    private readonly ISensorService _sensors;
    private readonly SettingsService _settings;
    private readonly NotificationService _notifications;
    private readonly DialogService _dialogs;

    public MainViewModel(
        NavigationService navigation, MachineState machine, ISensorService sensors,
        SettingsService settings, NotificationService notifications, DialogService dialogs)
    {
        _navigation = navigation;
        _machine = machine;
        _sensors = sensors;
        _settings = settings;
        _notifications = notifications;
        _dialogs = dialogs;

        NavItems = new ObservableCollection<NavItem>
        {
            new() { Key = PageKey.Dashboard, TitleKey = "NavDashboard", Glyph = "\u2302" },
            new() { Key = PageKey.Monitoring, TitleKey = "NavMonitoring", Glyph = "\u25E6" },
            new() { Key = PageKey.Cpu, TitleKey = "NavCpu", Glyph = "\u2699" },
            new() { Key = PageKey.Gpu, TitleKey = "NavGpu", Glyph = "\u25A3" },
            new() { Key = PageKey.Memory, TitleKey = "NavMemory", Glyph = "\u2261" },
            new() { Key = PageKey.Storage, TitleKey = "NavStorage", Glyph = "\u25A4" },
            new() { Key = PageKey.Motherboard, TitleKey = "NavMotherboard", Glyph = "\u25A6" },
            new() { Key = PageKey.Cooling, TitleKey = "NavCooling", Glyph = "\u2744" },
            new() { Key = PageKey.Power, TitleKey = "NavPower", Glyph = "\u26A1" },
            new() { Key = PageKey.Battery, TitleKey = "NavBattery", Glyph = "\u25AF" },
            new() { Key = PageKey.System, TitleKey = "NavSystem", Glyph = "\u2139" },
            new() { Key = PageKey.Testing, TitleKey = "NavTesting", Glyph = "\u25B6" },
            new() { Key = PageKey.Stress, TitleKey = "NavStress", Glyph = "\u26A0" },
            new() { Key = PageKey.Results, TitleKey = "NavResults", Glyph = "\u2713" },
            new() { Key = PageKey.Recommendations, TitleKey = "NavRecommendations", Glyph = "\u270E" },
            new() { Key = PageKey.History, TitleKey = "NavHistory", Glyph = "\u29D6" },
            new() { Key = PageKey.Comparison, TitleKey = "NavComparison", Glyph = "\u21CB" },
            new() { Key = PageKey.Reports, TitleKey = "NavReports", Glyph = "\u2637" },
            new() { Key = PageKey.Settings, TitleKey = "NavSettings", Glyph = "\u2699" },
            new() { Key = PageKey.About, TitleKey = "NavAbout", Glyph = "?" },
        };
        _navigation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NavigationService.CurrentKey))
                SyncNav();
        };
        _sensors.SensorsUpdated += (_, e) =>
        {
            SensorCount = _sensors.Sensors.Count;
            LastUpdate = e.TimestampUtc.ToLocalTime().ToString("HH:mm:ss");
        };
        SyncNav();
    }

    public ObservableCollection<NavItem> NavItems { get; }
    public NavigationService Navigation => _navigation;
    public NotificationService Notifications => _notifications;
    public MachineState Machine => _machine;

    [ObservableProperty]
    private bool _isNavCollapsed;

    [ObservableProperty]
    private int _sensorCount;

    [ObservableProperty]
    private string _lastUpdate = "—";

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _isMonitoring = true;

    public string Version => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
    public bool IsAdmin => _machine.Snapshot?.System.IsAdministrator ?? false;

    [RelayCommand]
    private void Navigate(PageKey key) => _navigation.Navigate(key);

    [RelayCommand]
    private void ToggleNav() => IsNavCollapsed = !IsNavCollapsed;

    [RelayCommand]
    private void OpenSettings() => _navigation.Navigate(PageKey.Settings);

    [RelayCommand]
    private void OpenNotifications()
    {
        var unread = _notifications.Alerts.Count(a => !a.Acknowledged);
        if (unread == 0)
        {
            _dialogs.ShowInfo("Notifications", "No new notifications.");
            return;
        }
        var top = _notifications.Alerts.Take(10).Select(a => $"[{a.Severity}] {a.Title}: {a.Message}");
        _dialogs.ShowInfo("Notifications", string.Join("\n\n", top));
        _notifications.AcknowledgeAll();
    }

    [RelayCommand]
    private async Task RestartAsAdminAsync()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
            };
            System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            _dialogs.ShowError("Restart failed", "Could not restart with administrator rights.", ex.Message);
        }
        await Task.CompletedTask;
    }

    private void SyncNav()
    {
        foreach (var item in NavItems)
            item.IsSelected = item.Key == _navigation.CurrentKey;
    }
}
