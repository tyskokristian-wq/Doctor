using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class ReportsViewModel : ViewModelBase
{
    private readonly IReportService _reports;
    private readonly ResultsViewModel _results;
    private readonly HistoryViewModel _history;
    private readonly LocalizationService _localization;

    public ReportsViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications,
        IReportService reports, ResultsViewModel results, HistoryViewModel history,
        LocalizationService localization)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _reports = reports;
        _results = results;
        _history = history;
        _localization = localization;
        Headers = new ObservableCollection<DiagnosticSessionHeader>();
    }

    public ObservableCollection<DiagnosticSessionHeader> Headers { get; }
    public ReportKind[] Kinds { get; } = [ReportKind.Summary, ReportKind.Detailed, ReportKind.Technical, ReportKind.ServiceCenter];
    public ReportFormat[] Formats { get; } = [ReportFormat.Pdf, ReportFormat.Html, ReportFormat.Json, ReportFormat.Csv];

    [ObservableProperty] private DiagnosticSessionHeader? _selected;
    [ObservableProperty] private ReportKind _selectedKind = ReportKind.Detailed;
    [ObservableProperty] private ReportFormat _selectedFormat = ReportFormat.Pdf;
    [ObservableProperty] private bool _hideSerials = true;
    [ObservableProperty] private string _organization = "";
    [ObservableProperty] private string _technician = "";
    [ObservableProperty] private string _workOrder = "";
    [ObservableProperty] private string _client = "";
    [ObservableProperty] private string _technicianComment = "";

    public override async void Activate()
    {
        HideSerials = Settings.Current.HideSerialNumbers;
        Organization = Settings.Current.OrganizationName ?? "";
        Technician = Settings.Current.TechnicianName ?? "";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        // Reuse history store via results VM session list is not exposed; load through history VM refresh.
        await _history.RefreshCommand.ExecuteAsync(null);
        RunOnUi(() =>
        {
            Headers.Clear();
            foreach (var h in _history.Headers) Headers.Add(h);
            Selected ??= Headers.FirstOrDefault();
        });
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (Selected is null)
        {
            Dialogs.ShowInfo("Reports", "Select a session first.");
            return;
        }
        var ext = SelectedFormat switch
        {
            ReportFormat.Pdf => "pdf",
            ReportFormat.Html => "html",
            ReportFormat.Json => "json",
            _ => "csv",
        };
        var path = Dialogs.SaveFile($"{ext.ToUpper()} files (*.{ext})|*.{ext}",
            $"PCDoctorPro-{Selected.StartedAtUtc:yyyyMMdd-HHmmss}.{ext}");
        if (path is null) return;
        try
        {
            IsBusy = true;
            // Load full session through history VM's store indirectly: use results VM if same session.
            DiagnosticSession? session = _results.Session?.Id == Selected.Id
                ? _results.Session
                : await LoadSessionAsync(Selected.Id);
            if (session is null)
            {
                Dialogs.ShowError("Reports", "Could not load the selected session.");
                return;
            }
            var options = new ReportOptions
            {
                HideSerialNumbers = HideSerials,
                OrganizationName = Organization,
                TechnicianName = Technician,
                WorkOrder = WorkOrder,
                ClientName = Client,
                TechnicianComment = TechnicianComment,
                Language = Settings.Current.Language,
            };
            await _reports.ExportAsync(session, SelectedKind, SelectedFormat, path, options);
            StatusMessage = $"Saved: {path}";
        }
        catch (Exception ex)
        {
            Dialogs.ShowError("Export failed", ex.Message, ex.ToString());
        }
        finally { IsBusy = false; }
    }

    private async Task<DiagnosticSession?> LoadSessionAsync(Guid id)
    {
        // Resolve store from history VM via reflection-free path: history VM holds it privately,
        // so re-query through the shared service provider is avoided — instead open directly.
        var store = (IDiagnosticSessionStore?)App.ServiceProvider?.GetService(typeof(IDiagnosticSessionStore));
        return store is null ? null : await store.LoadAsync(id);
    }
}

public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly LocalizationService _localization;
    private readonly IDiagnosticSessionStore _sessions;
    private AppSettings _edit = new();

    public SettingsViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications,
        LocalizationService localization, IDiagnosticSessionStore sessions)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _localization = localization;
        _sessions = sessions;
    }

    public AppSettings Edit
    {
        get => _edit;
        set => SetProperty(ref _edit, value);
    }

    [ObservableProperty] private string _databaseSize = "";
    public string[] Languages { get; } = ["ru", "en"];
    public int[] PollOptions { get; } = [500, 1000, 2000, 5000, 10000];

    public override async void Activate()
    {
        Edit = Clone(Settings.Current);
        try
        {
            var bytes = await _sessions.GetDatabaseBytesAsync();
            DatabaseSize = Core.Helpers.Formatting.Bytes((ulong)bytes);
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
    }

    [RelayCommand]
    private void Save()
    {
        Edit.Validate();
        Settings.Save(Edit);
        Sensors.PollInterval = TimeSpan.FromMilliseconds(Edit.SensorPollMs);
        _localization.Apply(Edit.Language);
        StatusMessage = "Settings saved.";
    }

    [RelayCommand]
    private void Reset()
    {
        if (!Dialogs.Confirm("Settings", "Restore default settings?")) return;
        Settings.ResetToDefaults();
        Edit = Clone(Settings.Current);
        _localization.Apply(Edit.Language);
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!Dialogs.Confirm("Data", "Delete ALL saved sessions?")) return;
        await _sessions.DeleteAllAsync();
        DatabaseSize = "0 B";
    }

    [RelayCommand]
    private void ExportSettings()
    {
        var path = Dialogs.SaveFile("JSON files (*.json)|*.json", "pcdoctorpro-settings.json");
        if (path is null) return;
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(Edit,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        StatusMessage = $"Exported: {path}";
    }

    [RelayCommand]
    private void ImportSettings()
    {
        var path = Dialogs.OpenFile("JSON files (*.json)|*.json");
        if (path is null) return;
        try
        {
            var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
            if (loaded is null) return;
            loaded.Validate();
            Edit = loaded;
            StatusMessage = "Settings imported. Press Save to apply.";
        }
        catch (Exception ex) { Dialogs.ShowError("Import failed", ex.Message); }
    }

    [RelayCommand]
    private void PickReportsFolder()
    {
        var folder = Dialogs.PickFolder();
        if (folder is not null) { Edit.ReportsFolder = folder; OnPropertyChanged(nameof(Edit)); }
    }

    private static AppSettings Clone(AppSettings s)
        => System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            System.Text.Json.JsonSerializer.Serialize(s)) ?? new AppSettings();
}

public sealed class AboutViewModel : ViewModelBase
{
    public AboutViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
    }

    public string Version => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0";
    public string Info => "PC Doctor Pro is a professional PC diagnostics application: real sensor monitoring, " +
        "deterministic benchmarks, controlled stress tests with independent safety protection, transparent scoring, " +
        "recommendations and professional reports. All processing is local; no telemetry is collected.";
}
