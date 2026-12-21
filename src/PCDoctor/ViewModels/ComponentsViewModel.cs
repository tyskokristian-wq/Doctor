using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctor.Core;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.ViewModels;

/// <summary>Отдельные тесты комплектующих (вне мастера).</summary>
public sealed partial class ComponentsViewModel : ObservableObject
{
    public static ComponentsViewModel Instance { get; } = new();

    public ObservableCollection<ComponentReport> Reports { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isIdle = true;
    [ObservableProperty] private string _status = "Выберите тест. Результаты полной диагностики тоже появятся здесь.";
    [ObservableProperty] private double _progress;

    private CancellationTokenSource? _cts;

    private ComponentsViewModel()
    {
        var last = SessionStore.Latest();
        if (last != null) LoadFromSession(last);
    }

    public void LoadFromSession(TestSession s)
    {
        App.Current?.Dispatcher.Invoke(() =>
        {
            Reports.Clear();
            foreach (var c in s.Components) Reports.Add(c);
        });
    }

    private void Upsert(ComponentReport r)
    {
        var existing = Reports.FirstOrDefault(x => x.Key == r.Key);
        if (existing != null) Reports[Reports.IndexOf(existing)] = r;
        else Reports.Add(r);
    }

    private async Task Run(Func<TestRunner, CancellationToken, Task> action)
    {
        if (IsRunning) return;
        if (!TestRunner.TryAcquire())
        {
            Status = "Сейчас уже идёт другой тест (полная диагностика или замер FPS). Дождитесь его окончания.";
            return;
        }
        IsRunning = true;
        IsIdle = false;
        _cts = new CancellationTokenSource();
        var progress = new Progress<ProgressInfo>(p =>
        {
            Status = p.Message;
            if (p.Percent.HasValue) Progress = p.Percent.Value;
            LogLines.Add($"{DateTime.Now:HH:mm:ss}  {p.Message}");
        });
        try
        {
            await action(new TestRunner(progress), _cts.Token);
            Status = "Готово.";
        }
        catch (OperationCanceledException) { Status = "Тест остановлен."; }
        catch (Exception ex)
        {
            Status = "Ошибка: " + ex.Message;
            Log.Error("Тест компонента", ex);
        }
        finally
        {
            TestRunner.Release();
            IsRunning = false;
            IsIdle = true;
            Progress = 0;
        }
    }

    [RelayCommand] private Task TestCpu() => Run(async (r, ct) => Upsert((await r.TestCpuAsync(ct)).report));
    [RelayCommand] private Task TestGpu() => Run(async (r, ct) => Upsert(await r.TestGpuAsync(ct)));
    [RelayCommand] private Task TestRam() => Run(async (r, ct) => Upsert(await r.TestMemoryAsync(ct)));
    [RelayCommand] private Task TestDisks() => Run(async (r, ct) => { foreach (var d in await r.TestDisksAsync(ct)) Upsert(d); });

    [RelayCommand]
    private Task TestAll() => Run(async (r, ct) =>
    {
        Upsert((await r.TestCpuAsync(ct)).report);
        Upsert(await r.TestMemoryAsync(ct));
        foreach (var d in await r.TestDisksAsync(ct)) Upsert(d);
        Upsert(await r.TestGpuAsync(ct));
    });

    [RelayCommand] private void Cancel() => _cts?.Cancel();
}
