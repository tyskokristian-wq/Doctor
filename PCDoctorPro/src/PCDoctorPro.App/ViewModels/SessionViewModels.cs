using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class ResultsViewModel : ViewModelBase
{
    private readonly IDiagnosticSessionStore _sessions;
    private readonly TestingViewModel _testing;

    public ResultsViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications,
        IDiagnosticSessionStore sessions, TestingViewModel testing)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _sessions = sessions;
        _testing = testing;
        Results = new ObservableCollection<TestResultBase>();
        Recommendations = new ObservableCollection<Recommendation>();
    }

    public ObservableCollection<TestResultBase> Results { get; }
    public ObservableCollection<Recommendation> Recommendations { get; }

    [ObservableProperty] private DiagnosticSession? _session;
    [ObservableProperty] private TestResultBase? _selectedResult;
    [ObservableProperty] private string _resultDetails = "";

    public override async void Activate() => await LoadLatestAsync();

    [RelayCommand]
    private async Task LoadLatestAsync()
    {
        if (_testing.LastSession is not null)
        {
            Show(_testing.LastSession);
            return;
        }
        try
        {
            var headers = await _sessions.ListAsync(new SessionQuery { Limit = 1 });
            var h = headers.FirstOrDefault();
            if (h is null) { StatusMessage = "No saved sessions yet."; return; }
            var session = await _sessions.LoadAsync(h.Id);
            if (session is not null) Show(session);
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    public void Show(DiagnosticSession session)
    {
        RunOnUi(() =>
        {
            Session = session;
            Results.Clear();
            foreach (var r in session.Results) Results.Add(r);
            Recommendations.Clear();
            foreach (var r in session.Recommendations) Recommendations.Add(r);
            SelectedResult = Results.FirstOrDefault();
        });
    }

    partial void OnSelectedResultChanged(TestResultBase? value)
    {
        if (value is null) { ResultDetails = ""; return; }
        var lines = new List<string>
        {
            $"Test: {value.Name} ({value.Kind})",
            $"Status: {value.Status}",
            $"Settings: {value.SettingsSummary}",
            $"Duration: {value.Duration}",
            $"Max CPU: {(value.MaxCpuTempC.HasValue ? $"{value.MaxCpuTempC:F1} °C" : "—")}",
            $"Throttling: {value.ThrottlingDetected} ({value.ThrottleEvidence})",
        };
        if (value is CpuTestResult c)
            lines.Add($"Score: {c.ScoreOpsPerSecond / 1e6:F1} Mops/s, stability {c.StabilityPct:F1}%, warm-up loss {c.WarmupLossPct:F1}%");
        if (value is GpuTestResult g)
            lines.Add($"FPS avg {g.AvgFps:F1}, 1% low {g.P1LowFps:F1}, frames {g.FramesRendered}, {g.RenderApi}");
        if (value is MemoryTestResult m)
            lines.Add($"Read {m.ReadMBps:F0} / write {m.WriteMBps:F0} / copy {m.CopyMBps:F0} MB/s, latency {m.LatencyNs:F0} ns, errors {m.Errors}");
        if (value is StorageTestResult s)
            lines.Add($"SeqR {s.SeqReadMBps:F0} / SeqW {s.SeqWriteMBps:F0} / RandR {s.RandReadMBps:F0} MB/s, cleanup: {s.TempFileCleanedUp}");
        if (value is CoolingTestResult cl)
            lines.Add($"Idle {cl.IdleTempC:F1} / load {cl.LoadTempC:F1} / max {cl.MaxTempC:F1} °C, headroom {cl.HeadroomC:F1} °C, recovery {cl.RecoveryTimeS:F0}s");
        foreach (var w in value.Warnings) lines.Add("Warning: " + w);
        if (value.ErrorMessage is not null) lines.Add("Error: " + value.ErrorMessage);
        if (value.TechnicalDetails is not null) lines.Add(value.TechnicalDetails);
        ResultDetails = string.Join("\n", lines);
    }
}

public sealed partial class RecommendationsViewModel : ViewModelBase
{
    private readonly ResultsViewModel _results;

    public RecommendationsViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications, ResultsViewModel results)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _results = results;
        Items = new ObservableCollection<Recommendation>();
    }

    public ObservableCollection<Recommendation> Items { get; }
    [ObservableProperty] private Recommendation? _selected;

    public override void Activate()
    {
        RunOnUi(() =>
        {
            Items.Clear();
            foreach (var r in _results.Session?.Recommendations ?? Enumerable.Empty<Recommendation>())
                Items.Add(r);
            Selected = Items.FirstOrDefault();
            if (Items.Count == 0) StatusMessage = "No recommendations. Run diagnostics first.";
        });
    }
}

public sealed partial class HistoryViewModel : ViewModelBase
{
    private readonly IDiagnosticSessionStore _sessions;
    private readonly ResultsViewModel _results;
    private readonly NavigationService _navigation;

    public HistoryViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications,
        IDiagnosticSessionStore sessions, ResultsViewModel results, NavigationService navigation)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _sessions = sessions;
        _results = results;
        _navigation = navigation;
        Headers = new ObservableCollection<DiagnosticSessionHeader>();
    }

    public ObservableCollection<DiagnosticSessionHeader> Headers { get; }
    [ObservableProperty] private DiagnosticSessionHeader? _selected;
    [ObservableProperty] private string _searchText = "";

    public override async void Activate() => await RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            var list = await _sessions.ListAsync(new SessionQuery { SearchText = SearchText, Limit = 200 });
            RunOnUi(() =>
            {
                Headers.Clear();
                foreach (var h in list) Headers.Add(h);
            });
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    private async Task OpenAsync()
    {
        if (Selected is null) return;
        var session = await _sessions.LoadAsync(Selected.Id);
        if (session is null) return;
        _results.Show(session);
        _navigation.Navigate(PageKey.Results);
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (Selected is null) return;
        if (!Dialogs.Confirm("Delete", $"Delete session '{Selected.Name}' ({Selected.StartedAtUtc})?")) return;
        await _sessions.DeleteAsync(Selected.Id);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ClearAllAsync()
    {
        if (!Dialogs.Confirm("Clear history", "Delete ALL saved sessions? This cannot be undone.")) return;
        await _sessions.DeleteAllAsync();
        await RefreshAsync();
    }
}

public sealed partial class ComparisonViewModel : ViewModelBase
{
    private readonly IDiagnosticSessionStore _sessions;

    public ComparisonViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications,
        IDiagnosticSessionStore sessions)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _sessions = sessions;
        Headers = new ObservableCollection<DiagnosticSessionHeader>();
        Rows = new ObservableCollection<CompareRow>();
        Warnings = new ObservableCollection<string>();
    }

    public ObservableCollection<DiagnosticSessionHeader> Headers { get; }
    public ObservableCollection<CompareRow> Rows { get; }
    public ObservableCollection<string> Warnings { get; }

    [ObservableProperty] private DiagnosticSessionHeader? _first;
    [ObservableProperty] private DiagnosticSessionHeader? _second;

    public override async void Activate()
    {
        try
        {
            var list = await _sessions.ListAsync(new SessionQuery { Limit = 200 });
            RunOnUi(() =>
            {
                Headers.Clear();
                foreach (var h in list) Headers.Add(h);
                First ??= Headers.ElementAtOrDefault(1);
                Second ??= Headers.ElementAtOrDefault(0);
            });
            await CompareAsync();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
    }

    [RelayCommand]
    private async Task CompareAsync()
    {
        RunOnUi(() => { Rows.Clear(); Warnings.Clear(); });
        if (First is null || Second is null) return;
        var a = await _sessions.LoadAsync(First.Id);
        var b = await _sessions.LoadAsync(Second.Id);
        if (a is null || b is null) return;

        if (a.Machine.HardwareFingerprint != b.Machine.HardwareFingerprint)
            Warnings.Add("Hardware configuration differs between the two sessions.");
        if (a.ScoringVersion != b.ScoringVersion)
            Warnings.Add($"Scoring versions differ ({a.ScoringVersion} vs {b.ScoringVersion}).");
        if (a.AppVersion != b.AppVersion)
            Warnings.Add($"App versions differ ({a.AppVersion} vs {b.AppVersion}).");

        void Row(string metric, string before, string after, string delta, bool? better)
            => Rows.Add(new CompareRow { Metric = metric, Before = before, After = after, Delta = delta, IsBetter = better });

        Row("Overall", S(a.Scores?.Overall?.Value), S(b.Scores?.Overall?.Value),
            D(b.Scores?.Overall?.Value, a.Scores?.Overall?.Value), B(b.Scores?.Overall?.Value, a.Scores?.Overall?.Value, true));
        Row("Performance", S(a.Scores?.Performance?.Value), S(b.Scores?.Performance?.Value),
            D(b.Scores?.Performance?.Value, a.Scores?.Performance?.Value), B(b.Scores?.Performance?.Value, a.Scores?.Performance?.Value, true));
        Row("Cooling", S(a.Scores?.Cooling?.Value), S(b.Scores?.Cooling?.Value),
            D(b.Scores?.Cooling?.Value, a.Scores?.Cooling?.Value), B(b.Scores?.Cooling?.Value, a.Scores?.Cooling?.Value, true));

        var aGpu = a.Results.OfType<GpuTestResult>().FirstOrDefault();
        var bGpu = b.Results.OfType<GpuTestResult>().FirstOrDefault();
        if (aGpu is not null && bGpu is not null)
        {
            if (aGpu.Width != bGpu.Width || aGpu.Height != bGpu.Height || aGpu.QualityPreset != bGpu.QualityPreset)
                Warnings.Add("GPU test resolution/preset differs; FPS is not directly comparable.");
            Row("Avg FPS", F(aGpu.AvgFps), F(bGpu.AvgFps), D(bGpu.AvgFps, aGpu.AvgFps), B(bGpu.AvgFps, aGpu.AvgFps, true));
            Row("1% low FPS", F(aGpu.P1LowFps), F(bGpu.P1LowFps), D(bGpu.P1LowFps, aGpu.P1LowFps), B(bGpu.P1LowFps, aGpu.P1LowFps, true));
        }
        var aCpu = a.Results.OfType<CpuTestResult>().FirstOrDefault();
        var bCpu = b.Results.OfType<CpuTestResult>().FirstOrDefault();
        if (aCpu is not null && bCpu is not null)
            Row("CPU Mops/s", M(aCpu.ScoreOpsPerSecond), M(bCpu.ScoreOpsPerSecond),
                D(bCpu.ScoreOpsPerSecond, aCpu.ScoreOpsPerSecond), B(bCpu.ScoreOpsPerSecond, aCpu.ScoreOpsPerSecond, true));
        var aCool = a.Results.OfType<CoolingTestResult>().FirstOrDefault();
        var bCool = b.Results.OfType<CoolingTestResult>().FirstOrDefault();
        if (aCool is not null && bCool is not null)
        {
            Row("Max temp", T(aCool.MaxTempC), T(bCool.MaxTempC), D(bCool.MaxTempC, aCool.MaxTempC, "°C"), B(bCool.MaxTempC, aCool.MaxTempC, false));
            Row("Headroom", T(aCool.HeadroomC), T(bCool.HeadroomC), D(bCool.HeadroomC, aCool.HeadroomC, "°C"), B(bCool.HeadroomC, aCool.HeadroomC, true));
        }
    }

    private static string S(double? v) => v.HasValue ? $"{v:F1}" : "—";
    private static string F(double? v) => v.HasValue ? $"{v:F1}" : "—";
    private static string M(double? v) => v.HasValue ? $"{v / 1e6:F1}" : "—";
    private static string T(double? v) => v.HasValue ? $"{v:F1} °C" : "—";
    private static string D(double? after, double? before, string suffix = "")
    {
        if (after is null || before is null) return "—";
        var d = after.Value - before.Value;
        return $"{(d >= 0 ? "+" : "")}{d:F1}{suffix}";
    }
    private static bool? B(double? after, double? before, bool higherBetter)
    {
        if (after is null || before is null) return null;
        if (Math.Abs(after.Value - before.Value) < 1e-9) return null;
        return higherBetter ? after > before : after < before;
    }
}

public sealed class CompareRow
{
    public string Metric { get; init; } = "";
    public string Before { get; init; } = "";
    public string After { get; init; } = "";
    public string Delta { get; init; } = "";
    public bool? IsBetter { get; init; }
}
