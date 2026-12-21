using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctor.Core;
using PCDoctor.Core.Analysis;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Models;
using PCDoctor.Core.Optimization;
using PCDoctor.Core.Services;

namespace PCDoctor.ViewModels;

public enum StepState { Pending, Running, Done, Failed, Skipped }

public sealed partial class StepItem : ObservableObject
{
    public int Number { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    [ObservableProperty] private StepState _state;
    [ObservableProperty] private string _result = "";
}

public sealed partial class TweakChoice : ObservableObject
{
    public Tweak Tweak { get; init; } = null!;
    [ObservableProperty] private bool _isSelected = true;
    public string Title => Tweak.Title;
    public string Category => Tweak.Category;
    public string Tags => $"{Tweak.ImpactText} · {Tweak.RiskText}" + (Tweak.RequiresReboot ? " · нужна перезагрузка" : "");
}

public sealed partial class WizardViewModel : ObservableObject
{
    public static WizardViewModel Instance { get; } = new();

    public ObservableCollection<StepItem> Steps { get; } = new()
    {
        new StepItem { Number = 1, Title = "Игровой тест «до»", Description = "FPS в 3 сценах + температуры под нагрузкой" },
        new StepItem { Number = 2, Title = "Тест комплектующих", Description = "Процессор, память, накопители, видеокарта: работа и охлаждение" },
        new StepItem { Number = 3, Title = "Оптимизация", Description = "Максимальная настройка Windows для игр (с возможностью отката)" },
        new StepItem { Number = 4, Title = "Игровой тест «после»", Description = "Повторный замер FPS и температур, сравнение" },
    };

    public ObservableCollection<string> LogLines { get; } = new();
    public ObservableCollection<ComponentReport> Components { get; } = new();
    public ObservableCollection<TweakChoice> PlannedTweaks { get; } = new();
    public ObservableCollection<ComparisonRow> Comparison { get; } = new();

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isIdle = true;
    [ObservableProperty] private string _stage = "Готово к запуску";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _progressIndeterminate;
    [ObservableProperty] private bool _awaitingOptimization;
    [ObservableProperty] private bool _awaitingReboot;
    [ObservableProperty] private bool _isFinished;
    [ObservableProperty] private string _verdict = "";
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private int _presetIndex = (int)AppSettings.Current.Preset;
    [ObservableProperty] private int _displayIndex = (int)AppSettings.Current.BenchDisplay;
    [ObservableProperty] private bool _maximumOptimization = true;
    [ObservableProperty] private bool _createRestorePoint = AppSettings.Current.CreateRestorePoint;
    [ObservableProperty] private string _liveSensors = "";
    [ObservableProperty] private string _estimatedTime = "";

    private CancellationTokenSource? _cts;
    private TestSession _session = new();
    private TaskCompletionSource<bool>? _optimizationDecision;
    private TaskCompletionSource<bool>? _rebootDecision;

    private WizardViewModel()
    {
        HardwareMonitor.Instance.Updated += s =>
            Application.Current?.Dispatcher.BeginInvoke(() =>
                LiveSensors = FormatSensors(s));
        UpdateEstimate();

        if (Program.ResumeRequested)
        {
            var saved = SessionStore.LoadCurrent();
            if (saved is { RebootPending: true })
            {
                _session = saved;
                Application.Current?.Dispatcher.BeginInvoke(async () => await ResumeAfterRebootAsync());
            }
            ResumeTask.Remove();
        }
    }

    private static string FormatSensors(SensorSnapshot s)
    {
        static string P(double? v, string unit) => v.HasValue ? $"{v:0}{unit}" : "—";
        return $"Сейчас:  CPU {P(s.CpuTemp, " °C")} · загрузка {P(s.CpuLoad, "%")}     GPU {P(s.GpuTemp, " °C")} · загрузка {P(s.GpuLoad, "%")} · {P(s.GpuClock, " МГц")}";
    }

    partial void OnPresetIndexChanged(int value)
    {
        AppSettings.Current.Preset = (TestPreset)value;
        AppSettings.Current.Save();
        UpdateEstimate();
    }

    partial void OnDisplayIndexChanged(int value)
    {
        AppSettings.Current.BenchDisplay = (BenchDisplayMode)value;
        AppSettings.Current.Save();
    }

    partial void OnCreateRestorePointChanged(bool value)
    {
        AppSettings.Current.CreateRestorePoint = value;
        AppSettings.Current.Save();
    }

    private void UpdateEstimate()
    {
        var s = AppSettings.Current;
        double sec = 2 * (8 + 3 * (s.SceneSeconds + 3) + 5) // два игровых теста
                     + s.CpuBenchSeconds * 2 + s.CpuStressSeconds + s.GpuStressSeconds + 40 + 30;
        EstimatedTime = $"Примерное время: {Math.Ceiling(sec / 60)} мин (без учёта перезагрузки)";
    }

    private void Ui(Action a) => Application.Current?.Dispatcher.Invoke(a);

    private void AddLog(string line)
    {
        Ui(() =>
        {
            LogLines.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            while (LogLines.Count > 400) LogLines.RemoveAt(0);
        });
        _session.Log.Add(line);
    }

    private IProgress<ProgressInfo> MakeProgress() => new Progress<ProgressInfo>(p =>
    {
        Stage = p.Stage;
        Message = p.Message;
        if (p.Percent.HasValue) { ProgressIndeterminate = false; Progress = p.Percent.Value; }
        LogLines.Add($"{DateTime.Now:HH:mm:ss}  {p.Message}");
        while (LogLines.Count > 400) LogLines.RemoveAt(0);
        _session.Log.Add(p.Message);
    });

    private void SetStep(int index, StepState state, string? result = null)
    {
        Ui(() =>
        {
            Steps[index].State = state;
            if (result != null) Steps[index].Result = result;
        });
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsRunning) return;
        Reset();
        _session = new TestSession { Preset = AppSettings.Current.Preset.ToString() };
        await RunAsync(fromStage: 0);
    }

    private void Reset()
    {
        foreach (var s in Steps) { s.State = StepState.Pending; s.Result = ""; }
        LogLines.Clear();
        Components.Clear();
        Comparison.Clear();
        PlannedTweaks.Clear();
        Verdict = "";
        ErrorText = "";
        IsFinished = false;
        Progress = 0;
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        _optimizationDecision?.TrySetResult(false);
        _rebootDecision?.TrySetResult(false);
    }

    [RelayCommand]
    private void ConfirmOptimization() => _optimizationDecision?.TrySetResult(true);

    [RelayCommand]
    private void SkipOptimization() => _optimizationDecision?.TrySetResult(false);

    [RelayCommand]
    private void RebootNow() => _rebootDecision?.TrySetResult(true);

    [RelayCommand]
    private void ContinueWithoutReboot() => _rebootDecision?.TrySetResult(false);

    [RelayCommand]
    private void SelectAllTweaks()
    {
        foreach (var t in PlannedTweaks) t.IsSelected = true;
    }

    private async Task RunAsync(int fromStage)
    {
        if (!TestRunner.TryAcquire())
        {
            Stage = "Занято";
            Message = "Сейчас уже идёт другой тест. Дождитесь его окончания.";
            return;
        }
        IsRunning = true;
        IsIdle = false;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var progress = MakeProgress();
        var runner = new TestRunner(progress);
        var sys = await SystemInfo.LoadAsync();

        try
        {
            // ---------------- Этап 1: игровой тест «до»
            if (fromStage <= 0)
            {
                SetStep(0, StepState.Running);
                ProgressIndeterminate = true;
                AddLog("=== Этап 1. Игровой тест до оптимизации ===");
                _session.Before = await runner.RunGamingTestAsync("Тест «до»", ct);
                SetStep(0, StepState.Done, $"{_session.Before.Bench.AvgFps:0} FPS · 1% low {_session.Before.Bench.AvgLow1:0} · CPU {TestRunner.Fmt(_session.Before.Thermals.CpuTempMax)} · GPU {TestRunner.Fmt(_session.Before.Thermals.GpuTempMax)}");
                _session.Stage = 1;
                SessionStore.SaveCurrent(_session);
            }

            // ---------------- Этап 2: комплектующие
            if (fromStage <= 1)
            {
                SetStep(1, StepState.Running);
                AddLog("=== Этап 2. Тест комплектующих ===");
                Ui(() => Components.Clear());
                _session.Components.Clear();
                var idle = (cpu: _session.Before?.Thermals.CpuTempIdle, gpu: _session.Before?.Thermals.GpuTempIdle);

                ProgressIndeterminate = true;
                var (cpuReport, cpuBench) = await runner.TestCpuAsync(ct, idle.cpu);
                _session.CpuBefore = cpuBench;
                AddComponent(cpuReport);

                ProgressIndeterminate = true;
                AddComponent(await runner.TestMemoryAsync(ct));

                foreach (var d in await runner.TestDisksAsync(ct)) AddComponent(d);

                ProgressIndeterminate = true;
                AddComponent(await runner.TestGpuAsync(ct, _session.Before?.Bench, idle.gpu));

                int problems = _session.Components.Sum(c => c.Performance.Recommendations.Count + (c.Cooling?.Recommendations.Count ?? 0));
                SetStep(1, StepState.Done, $"Проверено компонентов: {_session.Components.Count}, рекомендаций: {problems}");
                _session.Stage = 2;
                SessionStore.SaveCurrent(_session);
            }

            // ---------------- Этап 3: оптимизация
            bool needReboot = false;
            if (fromStage <= 2)
            {
                SetStep(2, StepState.Running);
                AddLog("=== Этап 3. Оптимизация ===");
                var set = MaximumOptimization ? TweakCatalog.Maximum(sys) : TweakCatalog.Recommended(sys);
                Ui(() =>
                {
                    PlannedTweaks.Clear();
                    foreach (var t in set) PlannedTweaks.Add(new TweakChoice { Tweak = t, IsSelected = true });
                });
                Stage = "Оптимизация";
                Message = "Проверьте список оптимизаций и нажмите «Применить».";
                ProgressIndeterminate = false;
                Progress = 0;

                _optimizationDecision = new TaskCompletionSource<bool>();
                AwaitingOptimization = true;
                bool apply = await _optimizationDecision.Task;
                AwaitingOptimization = false;
                ct.ThrowIfCancellationRequested();

                if (apply)
                {
                    var chosen = PlannedTweaks.Where(p => p.IsSelected).Select(p => p.Tweak).ToList();
                    var tweakProgress = new Progress<string>(m => { Message = m; AddLog(m); });
                    ProgressIndeterminate = true;
                    var results = await OptimizationEngine.ApplyAsync(chosen, CreateRestorePoint, tweakProgress, ct);
                    int ok = results.Count(r => r.Success);
                    _session.AppliedTweaks = results.Where(r => r.Success).Select(r => r.Tweak.Title).ToList();
                    needReboot = results.Any(r => r.Success && r.Tweak.RequiresReboot);
                    SetStep(2, StepState.Done, $"Применено: {ok} из {chosen.Count}" + (needReboot ? " · нужна перезагрузка" : ""));
                }
                else
                {
                    SetStep(2, StepState.Skipped, "Пропущено пользователем");
                }
                _session.Stage = 3;
                SessionStore.SaveCurrent(_session);
            }

            // ---------------- Перезагрузка (по желанию)
            if (needReboot)
            {
                Stage = "Перезагрузка";
                Message = "Часть оптимизаций (HAGS) вступит в силу после перезагрузки.";
                _rebootDecision = new TaskCompletionSource<bool>();
                AwaitingReboot = true;
                bool reboot = await _rebootDecision.Task;
                AwaitingReboot = false;
                ct.ThrowIfCancellationRequested();
                if (reboot)
                {
                    _session.RebootPending = true;
                    SessionStore.SaveCurrent(_session);
                    if (ResumeTask.Register())
                        AddLog("После входа в Windows PC Doctor запустится сам и продолжит тест.");
                    else
                        AddLog("⚠ Не удалось настроить автозапуск — после перезагрузки откройте PC Doctor вручную.");
                    ResumeTask.Reboot();
                    Stage = "Перезагрузка…";
                    return;
                }
            }

            await RunAfterTestAsync(runner, ct);
        }
        catch (OperationCanceledException)
        {
            Stage = "Остановлено";
            Message = "Тест прерван.";
            MarkRunningAs(StepState.Failed);
            AddLog("Тест прерван пользователем.");
        }
        catch (Exception ex)
        {
            Stage = "Ошибка";
            ErrorText = ex.Message;
            Message = ex.Message;
            MarkRunningAs(StepState.Failed);
            AddLog("✖ Ошибка: " + ex.Message);
            Log.Error("Мастер", ex);
        }
        finally
        {
            TestRunner.Release();
            IsRunning = false;
            IsIdle = true;
            ProgressIndeterminate = false;
            AwaitingOptimization = false;
            AwaitingReboot = false;
        }
    }

    private async Task RunAfterTestAsync(TestRunner runner, CancellationToken ct)
    {
        SetStep(3, StepState.Running);
        AddLog("=== Этап 4. Игровой тест после оптимизации ===");
        // Даём системе остыть до уровня первого теста, иначе сравнение нечестное
        await CoolDownAsync(ct);
        _session.After = await runner.RunGamingTestAsync("Тест «после»", ct);
        SetStep(3, StepState.Done, $"{_session.After.Bench.AvgFps:0} FPS · 1% low {_session.After.Bench.AvgLow1:0} · CPU {TestRunner.Fmt(_session.After.Thermals.CpuTempMax)} · GPU {TestRunner.Fmt(_session.After.Thermals.GpuTempMax)}");
        _session.Stage = 4;
        _session.RebootPending = false;
        Finish();
    }

    private async Task CoolDownAsync(CancellationToken ct)
    {
        var targetGpu = _session.Before?.Thermals.GpuTempIdle;
        if (targetGpu == null) return;
        Stage = "Остывание";
        for (int i = 0; i < 90; i++)
        {
            var g = HardwareMonitor.Instance.Current.GpuTemp;
            if (g == null || g <= targetGpu + 3) break;
            Message = $"Ждём остывания видеокарты до ~{targetGpu + 3:0} °C (сейчас {g:0} °C), чтобы сравнение было честным… {90 - i} с";
            await Task.Delay(1000, ct);
        }
    }

    private void Finish()
    {
        SessionStore.SaveCurrent(_session);
        SessionStore.Archive(_session);
        Ui(() =>
        {
            Comparison.Clear();
            foreach (var r in Core.Analysis.Comparison.Build(_session.Before, _session.After)) Comparison.Add(r);
            Verdict = Core.Analysis.Comparison.Verdict(_session.Before, _session.After);
            IsFinished = true;
        });
        Stage = "Готово";
        Message = Verdict;
        Progress = 100;
        AddLog("=== Готово ===  " + Verdict);
        ResultsViewModel.Instance.Load(_session);
        ComponentsViewModel.Instance.LoadFromSession(_session);
    }

    private async Task ResumeAfterRebootAsync()
    {
        Reset();
        if (!TestRunner.TryAcquire()) return;
        for (int i = 0; i < 3; i++) SetStep(i, StepState.Done, i == 2 ? "Применено до перезагрузки" : "Выполнено до перезагрузки");
        foreach (var c in _session.Components) Components.Add(c);
        IsRunning = true;
        IsIdle = false;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        try
        {
            AddLog("Продолжение после перезагрузки. Даём Windows 60 с на завершение загрузки…");
            for (int i = 60; i > 0; i--)
            {
                Stage = "Подготовка после перезагрузки";
                Message = $"Старт повторного теста через {i} с (фоновые службы завершают загрузку)";
                await Task.Delay(1000, ct);
            }
            await RunAfterTestAsync(new TestRunner(MakeProgress()), ct);
        }
        catch (OperationCanceledException)
        {
            Stage = "Остановлено";
            MarkRunningAs(StepState.Failed);
        }
        catch (Exception ex)
        {
            Stage = "Ошибка";
            ErrorText = ex.Message;
            MarkRunningAs(StepState.Failed);
            Log.Error("Мастер (продолжение)", ex);
        }
        finally
        {
            TestRunner.Release();
            IsRunning = false;
            IsIdle = true;
        }
    }

    private void AddComponent(ComponentReport r)
    {
        _session.Components.Add(r);
        Ui(() => Components.Add(r));
        AddLog($"{r.Name}: работа — {r.Performance.GradeName}" + (r.Cooling != null ? $", охлаждение — {r.Cooling.GradeName}" : ""));
        SessionStore.SaveCurrent(_session);
        ComponentsViewModel.Instance.LoadFromSession(_session);
    }

    private void MarkRunningAs(StepState state)
    {
        Ui(() =>
        {
            foreach (var s in Steps.Where(s => s.State == StepState.Running)) s.State = state;
        });
    }
}
