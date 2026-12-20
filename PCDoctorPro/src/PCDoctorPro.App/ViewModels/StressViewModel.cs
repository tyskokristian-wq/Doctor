using CommunityToolkit.Mvvm.Input;
using PCDoctorPro.App.Services;
using PCDoctorPro.Benchmarks.Common;
using PCDoctorPro.Benchmarks.Safety;
using PCDoctorPro.Benchmarks.StressTests;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Exceptions;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class StressViewModel : ViewModelBase
{
    private readonly MachineState _machine;
    private readonly Microsoft.Extensions.Logging.ILoggerFactory _logFactory;
    private CancellationTokenSource? _cts;

    public StressViewModel(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications, MachineState machine,
        Microsoft.Extensions.Logging.ILoggerFactory logFactory)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        _machine = machine;
        _logFactory = logFactory;
    }

    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _phase = "";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private int _selectedMinutes = 5;
    [ObservableProperty] private int _selectedLoad = 100;
    [ObservableProperty] private string _selectedTarget = "CPU";
    [ObservableProperty] private string _safetyState = "";
    [ObservableProperty] private StressTestResult? _result;

    public int[] MinuteOptions { get; } = [1, 3, 5, 10, 15, 30, 60];
    public int[] LoadOptions { get; } = [25, 50, 75, 100];
    public string[] TargetOptions { get; } = ["CPU", "GPU", "Memory", "CPU+GPU"];

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var ok = Dialogs.Confirm(
            (string)System.Windows.Application.Current.FindResource("ConfirmLoadTitle"),
            (string)System.Windows.Application.Current.FindResource("ConfirmLoadMessage"));
        if (!ok) return;

        IsRunning = true;
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        _cts = new CancellationTokenSource();
        using var safety = new SafetyMonitor(Sensors, _logFactory.CreateLogger<SafetyMonitor>());

        try
        {
            if (_machine.Snapshot is null) await _machine.RefreshAsync(_cts.Token);
            var machine = _machine.Snapshot!;
            var kind = SelectedTarget switch
            {
                "GPU" => TestKind.StressGpu,
                "Memory" => TestKind.StressMemory,
                "CPU+GPU" => TestKind.StressCombined,
                _ => TestKind.StressCpu,
            };
            var limits = SafetyLimitBuilder.Build(machine, TimeSpan.FromMinutes(SelectedMinutes),
                kind is TestKind.StressGpu or TestKind.StressCombined,
                Settings.Current.CustomCpuTempLimitC, Settings.Current.CustomGpuTempLimitC);
            if (limits is null)
            {
                Dialogs.ShowError("Blocked", "No safe thermal limits could be established. The stress test is blocked.");
                return;
            }
            safety.Arm(limits);
            safety.SafetyStopRequested += (_, e) =>
            {
                SafetyState = $"SAFETY STOP: {e.Reason} — {e.Details}";
                _cts?.Cancel();
            };

            var benchmark = new StressBenchmark(_logFactory.CreateLogger<StressBenchmark>(), kind);
            var context = new BenchmarkContext
            {
                Machine = machine, Sensors = Sensors, Safety = safety,
                WorkingDirectory = Infrastructure.Storage.AppPaths.TempDirectory,
                Options = new Dictionary<string, string>
                {
                    ["duration_min"] = SelectedMinutes.ToString(),
                    ["load_pct"] = SelectedLoad.ToString(),
                },
                IsAdministrator = machine.System.IsAdministrator,
            };
            var runner = new BenchmarkRunner(_logFactory.CreateLogger<BenchmarkRunner>());
            var progress = new Progress<BenchmarkProgress>(p => RunOnUi(() =>
            {
                Progress = p.Fraction;
                Phase = p.Phase;
                var st = safety.GetState();
                SafetyState = $"CPU {st.HottestCpuC:F1} °C • GPU {st.HottestGpuC:F1} °C • {st.Elapsed:mm\\:ss}";
            }));
            var res = await runner.ExecuteAsync(benchmark, context, progress, _cts.Token);
            Result = res as StressTestResult;
            StatusMessage = $"Finished: {res.Status}";
        }
        catch (TestCancelledException) { StatusMessage = "Cancelled."; }
        catch (SafetyStopException ex)
        {
            StatusMessage = $"Safety stop: {ex.Message}";
            Dialogs.ShowError("Safety stop", ex.Message);
        }
        catch (OperationCanceledException) { StatusMessage = "Stopped."; }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
            Dialogs.ShowError("Stress test failed", ex.Message, ex.ToString());
        }
        finally
        {
            try { safety.Disarm(); } catch { /* Best-effort cleanup path: must never throw. */ }
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
            StartCommand.NotifyCanExecuteChanged();
            StopCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanStart() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _cts?.Cancel();

    private bool CanStop() => IsRunning;
}
