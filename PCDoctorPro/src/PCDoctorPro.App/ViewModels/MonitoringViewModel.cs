using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;
using PCDoctorPro.Infrastructure.Services;
using SkiaSharp;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class SensorRow : ObservableObject
{
    public SensorReading Reading { get; }
    public SensorRow(SensorReading reading) => Reading = reading;
    public string Name => Reading.Descriptor.Name;
    public string Component => Reading.Descriptor.ComponentName;
    public string Kind => Reading.Descriptor.Kind.ToString();
    public string Value => Reading.Value.HasValue ? $"{Reading.Value:F1} {Reading.Descriptor.Unit}" : "—";
    public string MinMax => $"{(Reading.Min.HasValue ? Reading.Min.Value.ToString("F1") : "—")} / {(Reading.Max.HasValue ? Reading.Max.Value.ToString("F1") : "—")}";
    [ObservableProperty] private bool _isCharted;
}

public sealed partial class MonitoringViewModel : ViewModelBase
{
    private readonly MonitoringStore _store;
    private readonly CsvMonitoringWriter _csv = new();
    private readonly string[] _palette = ["#3B82F6", "#8B5CF6", "#22C55E", "#F59E0B", "#EF4444", "#84CC16"];

    public MonitoringViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications, MonitoringStore store)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _store = store;
        SensorRows = new ObservableCollection<SensorRow>();
        Series = new ObservableCollection<ISeries>();
        PollOptions = new ObservableCollection<int> { 500, 1000, 2000, 5000, 10000 };
        SelectedPollMs = settings.Current.SensorPollMs;
        WindowOptions = new ObservableCollection<int> { 1, 5, 15, 30, 60, 360 };
        SelectedWindowMin = 5;
        Sensors.SensorsUpdated += (_, _) => RefreshRows();
    }

    public ObservableCollection<SensorRow> SensorRows { get; }
    public ObservableCollection<ISeries> Series { get; }
    public ObservableCollection<int> PollOptions { get; }
    public ObservableCollection<int> WindowOptions { get; }
    public Axis[] XAxes { get; } = [new Axis { LabelsPaint = new SolidColorPaint(new SKColor(148, 163, 184)), TextSize = 11 }];
    public Axis[] YAxes { get; } = [new Axis { LabelsPaint = new SolidColorPaint(new SKColor(148, 163, 184)), TextSize = 11 }];

    [ObservableProperty] private int _selectedPollMs;
    [ObservableProperty] private int _selectedWindowMin;
    [ObservableProperty] private string _filterText = "";
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private bool _isRecording;

    public override void Activate() => RefreshRows();

    partial void OnSelectedPollMsChanged(int value)
    {
        Sensors.PollInterval = TimeSpan.FromMilliseconds(value);
        Settings.Current.SensorPollMs = value;
        Settings.Save();
    }

    partial void OnIsPausedChanged(bool value) => _store.IsPaused = value;

    private void RefreshRows()
    {
        var sensors = Sensors.Sensors
            .Where(s => string.IsNullOrWhiteSpace(FilterText)
                || s.Descriptor.Name.Contains(FilterText, StringComparison.OrdinalIgnoreCase)
                || s.Descriptor.ComponentName.Contains(FilterText, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Descriptor.Component).ThenBy(s => s.Descriptor.Kind).ThenBy(s => s.Descriptor.Name)
            .ToList();
        RunOnUi(() =>
        {
            var charted = SensorRows.Where(r => r.IsCharted).Select(r => r.Reading.Descriptor.Id).ToHashSet();
            SensorRows.Clear();
            foreach (var s in sensors)
                SensorRows.Add(new SensorRow(s) { IsCharted = charted.Contains(s.Descriptor.Id) });
            RebuildChart();
        });
    }

    [RelayCommand]
    private void RebuildChart()
    {
        var window = TimeSpan.FromMinutes(SelectedWindowMin);
        var charted = SensorRows.Where(r => r.IsCharted).Take(6).ToList();
        Series.Clear();
        for (var i = 0; i < charted.Count; i++)
        {
            var row = charted[i];
            var data = _store.GetSeries(row.Reading.Descriptor.Id, window);
            var step = Math.Max(1, data.Length / 300);
            var values = new ObservableCollection<double>();
            for (var j = 0; j < data.Length; j += step) values.Add(data[j].Value);
            var color = SKColor.Parse(_palette[i % _palette.Length]);
            Series.Add(new LineSeries<double>
            {
                Name = $"{row.Component} — {row.Name}",
                Values = values,
                Fill = null,
                Stroke = new SolidColorPaint(color) { StrokeThickness = 2 },
                GeometrySize = 0,
            });
        }
        OnPropertyChanged(nameof(Series));
    }

    [RelayCommand]
    private void ResetMinMax() => Sensors.ResetMinMax();

    [RelayCommand]
    private void ToggleRecording()
    {
        if (IsRecording)
        {
            _csv.Stop();
            IsRecording = false;
            StatusMessage = "CSV recording stopped.";
            return;
        }
        var path = Dialogs.SaveFile("CSV files (*.csv)|*.csv", $"monitoring-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        if (path is null) return;
        _csv.Start(path, Sensors.Sensors);
        // Hook periodic appends via existing sensor ticks.
        Sensors.SensorsUpdated += AppendCsv;
        IsRecording = true;
        StatusMessage = $"Recording to {path}";
    }

    private void AppendCsv(object? sender, Core.Interfaces.SensorUpdatedEventArgs e)
    {
        if (!IsRecording)
        {
            Sensors.SensorsUpdated -= AppendCsv;
            return;
        }
        _csv.Append(e.TimestampUtc, Sensors.Sensors);
    }
}
