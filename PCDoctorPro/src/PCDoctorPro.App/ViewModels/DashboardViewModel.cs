using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class ComponentCardModel : ObservableObject
{
    public ComponentType Component { get; init; }
    public string Title { get; init; } = "";
    public string Model { get; init; } = "";
    public string Glyph { get; init; } = "";
    [ObservableProperty] private string _temperature = "—";
    [ObservableProperty] private string _load = "—";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private double? _score;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private ObservableCollection<double> _history = new();
}

public sealed partial class DashboardViewModel : ViewModelBase
{
    private readonly MachineState _machine;
    private readonly MonitoringStore _store;
    private readonly NavigationService _navigation;
    private readonly IDiagnosticSessionStore _sessions;

    public DashboardViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications, MachineState machine,
        MonitoringStore store, NavigationService navigation, IDiagnosticSessionStore sessions)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _machine = machine;
        _store = store;
        _navigation = navigation;
        _sessions = sessions;
        Cards = new ObservableCollection<ComponentCardModel>();
        Sensors.SensorsUpdated += (_, _) => RefreshLive();
    }

    public ObservableCollection<ComponentCardModel> Cards { get; }
    public MachineState Machine => _machine;

    [ObservableProperty] private double? _overallScore;
    [ObservableProperty] private double? _performanceScore;
    [ObservableProperty] private double? _coolingScore;
    [ObservableProperty] private double? _healthScore;
    [ObservableProperty] private double? _stabilityScore;
    [ObservableProperty] private bool _hasScores;
    [ObservableProperty] private ObservableCollection<Recommendation> _topRecommendations = new();
    [ObservableProperty] private ObservableCollection<AppAlert> _recentAlerts = new();

    public override async void Activate()
    {
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (_machine.Snapshot is null)
                await _machine.RefreshAsync();
            BuildCards();
            RefreshLive();
            await LoadLatestScoresAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenComponent(ComponentType component)
    {
        var page = component switch
        {
            ComponentType.Cpu => PageKey.Cpu,
            ComponentType.Gpu => PageKey.Gpu,
            ComponentType.Memory => PageKey.Memory,
            ComponentType.Storage => PageKey.Storage,
            ComponentType.Motherboard => PageKey.Motherboard,
            ComponentType.Cooling => PageKey.Cooling,
            ComponentType.PowerSupply => PageKey.Power,
            ComponentType.Battery => PageKey.Battery,
            _ => PageKey.Monitoring,
        };
        _navigation.Navigate(page);
    }

    [RelayCommand] private void QuickCheck() => _navigation.Navigate(PageKey.Testing);
    [RelayCommand] private void FullDiagnostics() => _navigation.Navigate(PageKey.Testing);
    [RelayCommand] private void StressTest() => _navigation.Navigate(PageKey.Stress);
    [RelayCommand] private void CreateReport() => _navigation.Navigate(PageKey.Reports);

    private void BuildCards()
    {
        var snap = _machine.Snapshot;
        if (snap is null) return;
        RunOnUi(() =>
        {
            Cards.Clear();
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.Cpu, Title = "CPU", Model = snap.Cpu.Name, Glyph = "\u2699",
                Subtitle = $"{snap.Cpu.PhysicalCores}C/{snap.Cpu.LogicalProcessors}T • {Core.Helpers.Formatting.Mhz(snap.Cpu.MaxClockMhz)}",
            });
            var gpu = snap.Gpus.FirstOrDefault();
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.Gpu, Title = "GPU",
                Model = gpu?.Name ?? "Not detected", Glyph = "\u25A3",
                Subtitle = gpu is null ? "" : Core.Helpers.Formatting.Bytes(gpu.DedicatedMemoryBytes ?? 0),
            });
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.Memory, Title = "RAM",
                Model = $"{Core.Helpers.Formatting.Bytes(snap.Memory.TotalBytes)} {snap.Memory.Technology}",
                Glyph = "\u2261", Subtitle = $"{snap.Memory.SpeedMtps} MT/s • {snap.Memory.PopulatedSlots}/{snap.Memory.SlotCount} slots",
            });
            var drive = snap.Storage.FirstOrDefault();
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.Storage, Title = "Storage",
                Model = drive?.Model ?? "Not detected", Glyph = "\u25A4",
                Subtitle = drive is null ? "" : $"{Core.Helpers.Formatting.Bytes(drive.SizeBytes)} • {drive.MediaType}",
            });
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.Motherboard, Title = "Motherboard",
                Model = $"{snap.Motherboard.Manufacturer} {snap.Motherboard.Product}".Trim(), Glyph = "\u25A6",
                Subtitle = snap.Motherboard.BiosVersion,
            });
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.Cooling, Title = "Cooling", Model = "Fans & temperatures", Glyph = "\u2744",
            });
            Cards.Add(new ComponentCardModel
            {
                Component = ComponentType.PowerSupply, Title = "Power", Model = "Consumption & voltages", Glyph = "\u26A1",
            });
            if (snap.Battery is { Present: true })
                Cards.Add(new ComponentCardModel
                {
                    Component = ComponentType.Battery, Title = "Battery",
                    Model = snap.Battery.Name, Glyph = "\u25AF",
                    Subtitle = $"Wear {snap.Battery.WearPercent:F1}%",
                });
        });
    }

    private void RefreshLive()
    {
        var cards = Cards.ToList();
        if (cards.Count == 0) return;
        foreach (var card in cards)
        {
            var temps = Sensors.FindByKind(SensorKind.Temperature, card.Component);
            var loads = Sensors.FindByKind(SensorKind.Load, card.Component);
            var t = temps.FirstOrDefault(s => s.Value.HasValue)?.Value;
            var l = loads.FirstOrDefault(s => s.Value.HasValue)?.Value;
            var tempText = t.HasValue ? $"{t:F1} °C" : "—";
            var loadText = l.HasValue ? $"{l:F0}%" : "—";
            var firstTemp = temps.FirstOrDefault();
            var history = firstTemp is null
                ? new ObservableCollection<double>()
                : _store.GetObservable(firstTemp.Descriptor.Id, TimeSpan.FromSeconds(60));
            RunOnUi(() =>
            {
                card.Temperature = tempText;
                card.Load = loadText;
                card.History = history;
            });
        }
    }

    private async Task LoadLatestScoresAsync()
    {
        try
        {
            var headers = await _sessions.ListAsync(new SessionQuery { Limit = 1 });
            var header = headers.FirstOrDefault(h => h.OverallScore.HasValue || h.Status == TestStatus.Completed);
            if (header is null)
            {
                RunOnUi(() => HasScores = false);
                return;
            }
            var session = await _sessions.LoadAsync(header.Id);
            RunOnUi(() =>
            {
                OverallScore = session?.Scores?.Overall?.Value;
                PerformanceScore = session?.Scores?.Performance?.Value;
                CoolingScore = session?.Scores?.Cooling?.Value;
                HealthScore = session?.Scores?.Health?.Value;
                StabilityScore = session?.Scores?.Stability?.Value;
                HasScores = OverallScore.HasValue;
                TopRecommendations = new ObservableCollection<Recommendation>(
                    (session?.Recommendations ?? new List<Recommendation>()).Take(5).ToList());
            });
        }
        catch { RunOnUi(() => HasScores = false); }
    }
}
