using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctor.Core;
using PCDoctor.Core.Analysis;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.ViewModels;

public sealed partial class ResultsViewModel : ObservableObject
{
    public static ResultsViewModel Instance { get; } = new();

    public ObservableCollection<ComparisonRow> Rows { get; } = new();
    public ObservableCollection<TestSession> History { get; } = new();

    [ObservableProperty] private TestSession? _session;
    [ObservableProperty] private string _verdict = "";
    [ObservableProperty] private bool _hasData;
    [ObservableProperty] private string _header = "Результатов пока нет";
    [ObservableProperty] private string _fpsBefore = "—";
    [ObservableProperty] private string _fpsAfter = "—";
    [ObservableProperty] private string _fpsDelta = "";
    [ObservableProperty] private double _fpsDeltaValue = double.NaN;

    public event Action? DataChanged;

    private ResultsViewModel()
    {
        var latest = SessionStore.Latest();
        if (latest != null) Load(latest);
        ReloadHistory();
    }

    public void ReloadHistory()
    {
        History.Clear();
        foreach (var h in SessionStore.History()) History.Add(h);
    }

    public void Load(TestSession s)
    {
        App.Current?.Dispatcher.Invoke(() =>
        {
            Session = s;
            Rows.Clear();
            foreach (var r in Comparison.Build(s.Before, s.After)) Rows.Add(r);
            Verdict = Comparison.Verdict(s.Before, s.After);
            HasData = s.Before != null || s.After != null;
            Header = $"Сессия от {s.Started:dd.MM.yyyy HH:mm}";
            FpsBefore = s.Before != null ? $"{s.Before.Bench.AvgFps:0}" : "—";
            FpsAfter = s.After != null ? $"{s.After.Bench.AvgFps:0}" : "—";
            if (s.Before != null && s.After != null && s.Before.Bench.AvgFps > 0)
            {
                FpsDeltaValue = (s.After.Bench.AvgFps - s.Before.Bench.AvgFps) / s.Before.Bench.AvgFps * 100;
                FpsDelta = $"{FpsDeltaValue:+0.0;-0.0;0}%";
            }
            else
            {
                FpsDeltaValue = double.NaN;
                FpsDelta = "";
            }
            ReloadHistory();
            DataChanged?.Invoke();
        });
    }

    [RelayCommand]
    private void ExportReport()
    {
        if (Session == null) return;
        var path = ReportBuilder.Save(Session);
        Shell.OpenUrl(path);
    }

    [RelayCommand]
    private void OpenFolder() => Shell.OpenUrl(AppPaths.ReportsDir);

    [RelayCommand]
    private void OpenSession(TestSession? s)
    {
        if (s != null) Load(s);
    }
}
