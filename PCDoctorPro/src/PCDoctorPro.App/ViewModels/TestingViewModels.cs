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

public sealed partial class TestingViewModel : ViewModelBase
{
    private readonly TestOrchestrator _orchestrator;
    private readonly NavigationService _navigation;
    private CancellationTokenSource? _cts;

    public TestingViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications,
        TestOrchestrator orchestrator, NavigationService navigation)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _orchestrator = orchestrator;
        _navigation = navigation;
        Log = new ObservableCollection<string>();
        SelectedOptions = new TestSelection();
    }

    public ObservableCollection<string> Log { get; }
    public TestSelection SelectedOptions { get; }

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _phase = "";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private DiagnosticSession? _lastSession;
    [ObservableProperty] private string _elapsed = "";

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task QuickCheckAsync()
    {
        await RunAsync("Quick diagnostics", TestKind.QuickCheck, _orchestrator.QuickPlan());
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task FullDiagnosticsAsync()
    {
        var ok = Dialogs.Confirm(
            (string)System.Windows.Application.Current.FindResource("ConfirmLoadTitle"),
            (string)System.Windows.Application.Current.FindResource("ConfirmLoadMessage"));
        if (!ok) return;
        await RunAsync("Full diagnostics", TestKind.FullDiagnostics, _orchestrator.FullPlan());
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task CustomAsync()
    {
        var plan = BuildCustomPlan();
        if (plan.Count == 0)
        {
            Dialogs.ShowInfo("Custom diagnostics", "Select at least one test.");
            return;
        }
        await RunAsync("Custom diagnostics", TestKind.CustomDiagnostics, plan);
    }

    private bool CanStart() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        _cts?.Cancel();
        StatusMessage = "Stopping…";
    }

    private bool CanStop() => IsRunning;

    private async Task RunAsync(string name, TestKind kind, IReadOnlyList<TestOrchestrator.TestPlanItem> plan)
    {
        IsRunning = true;
        StopCommand.NotifyCanExecuteChanged();
        QuickCheckCommand.NotifyCanExecuteChanged();
        FullDiagnosticsCommand.NotifyCanExecuteChanged();
        CustomCommand.NotifyCanExecuteChanged();
        RunOnUi(() => Log.Clear());
        _cts = new CancellationTokenSource();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var progress = new Progress<OrchestratorProgress>(p => RunOnUi(() =>
            {
                Progress = p.Fraction;
                Phase = p.Phase;
                Elapsed = sw.Elapsed.ToString(@"mm\:ss");
                if (!string.IsNullOrEmpty(p.Phase) && (Log.Count == 0 || Log[^1] != p.Phase))
                    Log.Add($"[{DateTime.Now:HH:mm:ss}] {p.Phase} {p.Detail}");
            }));
            LastSession = await _orchestrator.RunAsync(name, kind, plan, progress, _cts.Token);
            StatusMessage = $"Done: {LastSession.Status}. Overall {LastSession.Scores?.Overall?.Value:F1}/100.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Cancelled.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            Dialogs.ShowError("Diagnostics failed", ex.Message, ex.ToString());
        }
        finally
        {
            sw.Stop();
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
            StopCommand.NotifyCanExecuteChanged();
            QuickCheckCommand.NotifyCanExecuteChanged();
            FullDiagnosticsCommand.NotifyCanExecuteChanged();
            CustomCommand.NotifyCanExecuteChanged();
        }
    }

    private IReadOnlyList<TestOrchestrator.TestPlanItem> BuildCustomPlan()
    {
        var s = Settings.Current;
        var plan = new List<TestOrchestrator.TestPlanItem>();
        if (SelectedOptions.Cpu)
            plan.Add(new(TestKind.CpuMultiThread, "CPU multi-thread",
                new() { ["duration_s"] = s.DefaultCpuDurationS.ToString(), ["repetitions"] = s.DefaultCpuRepetitions.ToString() }, true));
        if (SelectedOptions.Gpu)
            plan.Add(new(TestKind.GpuRender, "GPU 3D render",
                new() { ["preset"] = s.GpuPreset, ["width"] = s.GpuWidth.ToString(), ["height"] = s.GpuHeight.ToString(), ["duration_s"] = s.GpuDurationS.ToString() }, false));
        if (SelectedOptions.Memory)
            plan.Add(new(TestKind.MemoryBandwidth, "Memory bandwidth",
                new() { ["size_mb"] = s.MemoryTestSizeMb.ToString(), ["reserve_mb"] = s.MemoryReserveMb.ToString() }, true));
        if (SelectedOptions.StorageRead)
            plan.Add(new(TestKind.StorageSequentialRead, "Storage sequential read",
                new() { ["size_mb"] = s.StorageTestSizeMb.ToString() }, true));
        if (SelectedOptions.StorageWrite)
        {
            var ok = Dialogs.Confirm(
                (string)System.Windows.Application.Current.FindResource("ConfirmWriteTitle"),
                (string)System.Windows.Application.Current.FindResource("ConfirmWriteMessage"));
            if (ok)
                plan.Add(new(TestKind.StorageSequentialWrite, "Storage sequential write",
                    new() { ["size_mb"] = Math.Min(256, s.StorageTestSizeMb).ToString() }, true));
        }
        if (SelectedOptions.Cooling)
            plan.Add(new(TestKind.CoolingCheck, "Cooling check (CPU)",
                new() { ["target"] = "cpu", ["load_s"] = "90", ["idle_s"] = "15", ["cooldown_s"] = "45" }, false));
        return plan;
    }

    [RelayCommand]
    private void OpenResults() => _navigation.Navigate(PageKey.Results);
}

public sealed partial class TestSelection : ObservableObject
{
    [ObservableProperty] private bool _cpu = true;
    [ObservableProperty] private bool _gpu = true;
    [ObservableProperty] private bool _memory = true;
    [ObservableProperty] private bool _storageRead = true;
    [ObservableProperty] private bool _storageWrite;
    [ObservableProperty] private bool _cooling;
}
