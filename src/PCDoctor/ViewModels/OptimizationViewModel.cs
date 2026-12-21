using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Optimization;
using PCDoctor.Core.Services;

namespace PCDoctor.ViewModels;

public sealed partial class TweakItem : ObservableObject
{
    public Tweak Tweak { get; init; } = null!;
    public string Title => Tweak.Title;
    public string Description => Tweak.Description;
    public string ImpactText => Tweak.ImpactText;
    public string RiskText => Tweak.RiskText;
    public bool RequiresReboot => Tweak.RequiresReboot;
    public bool IsAction => Tweak.IsAction;

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isApplied;
    [ObservableProperty] private string? _notApplicable;
    [ObservableProperty] private bool _isRecommended;

    public bool IsAvailable => NotApplicable == null;
    public string StatusText => IsAction ? "Действие" : IsApplied ? "Применено" : "Не применено";

    partial void OnIsAppliedChanged(bool value) => OnPropertyChanged(nameof(StatusText));
    partial void OnNotApplicableChanged(string? value) => OnPropertyChanged(nameof(IsAvailable));
}

public sealed class TweakGroup
{
    public string Name { get; init; } = "";
    public ObservableCollection<TweakItem> Items { get; } = new();
}

public sealed partial class OptimizationViewModel : ObservableObject
{
    public static OptimizationViewModel Instance { get; } = new();

    public ObservableCollection<TweakGroup> Groups { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();
    public ObservableCollection<string> ManualTips { get; } = new();

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private int _appliedCount;
    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private bool _createRestorePoint = AppSettings.Current.CreateRestorePoint;
    [ObservableProperty] private bool _rebootRecommended;

    private OptimizationViewModel()
    {
        foreach (var g in TweakCatalog.All.GroupBy(t => t.Category))
        {
            var group = new TweakGroup { Name = g.Key };
            foreach (var t in g) group.Items.Add(new TweakItem { Tweak = t });
            Groups.Add(group);
        }
        _ = RefreshAsync();
    }

    private IEnumerable<TweakItem> All => Groups.SelectMany(g => g.Items);

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        Status = "Проверяю текущие настройки…";
        var sys = await SystemInfo.LoadAsync();
        var states = await Task.Run(() => All.Select(i => (i, applied: SafeApplied(i.Tweak), na: i.Tweak.NotApplicableReason(sys), rec: i.Tweak.IsRecommended(sys))).ToList());
        foreach (var (i, applied, na, rec) in states)
        {
            i.IsApplied = applied;
            i.NotApplicable = na;
            i.IsRecommended = rec;
        }
        AppliedCount = All.Count(i => i.IsApplied);
        TotalCount = All.Count(i => !i.IsAction && i.IsAvailable);
        Status = $"Применено оптимизаций: {AppliedCount} из {TotalCount}";
        BuildManualTips(sys);
        IsBusy = false;
    }

    private static bool SafeApplied(Tweak t)
    {
        try { return t.IsApplied(); } catch { return false; }
    }

    private void BuildManualTips(SystemInfo s)
    {
        ManualTips.Clear();
        if (s.IsNvidia)
        {
            ManualTips.Add("Панель управления NVIDIA → Управление параметрами 3D → «Режим управления электропитанием» = «Предпочтителен режим максимальной производительности».");
            ManualTips.Add("Там же: «Режим низкой задержки» = «Вкл.» (меньше задержка ввода в играх, упирающихся в видеокарту).");
            ManualTips.Add("«Фильтрация текстур — качество» = «Высокая производительность» (+1–3% FPS).");
            ManualTips.Add("«Размер кэша шейдеров» = «10 ГБ» или «Без ограничений» — меньше статтеров при подгрузке шейдеров.");
            ManualTips.Add("«Вертикальная синхронизация» = «Выкл.» (или G-SYNC + ограничение FPS на 3 ниже частоты монитора).");
            ManualTips.Add("Регулировка размеров и положения рабочего стола: масштабирование — «На графическом процессоре».");
        }
        if (s.RamRatedSpeed > s.RamConfiguredSpeed && s.RamConfiguredSpeed > 0)
            ManualTips.Add($"BIOS: включите XMP — память сейчас работает на {s.RamConfiguredSpeed} МГц вместо {s.RamRatedSpeed} МГц.");
        if (s.RamModules.Count == 1)
            ManualTips.Add("Добавьте второй модуль памяти такого же объёма и частоты — двухканальный режим даёт ощутимый прирост FPS на 4-ядерных процессорах.");
        ManualTips.Add("В играх ограничьте FPS (в настройках игры или через RTSS) чуть ниже стабильного минимума — кадры станут ровнее, а нагрев меньше.");
        ManualTips.Add("Закрывайте перед игрой браузер, лаунчеры и оверлеи (Discord, GeForce Experience): на 4-ядерном CPU это заметно поднимает 1% low.");
        if (s.RefreshRate > 0)
            ManualTips.Add($"Проверьте, что в Параметры → Дисплей → Расширенные параметры выбрана максимальная частота монитора (сейчас {s.RefreshRate} Гц).");
    }

    [RelayCommand]
    private void SelectRecommended()
    {
        var sys = SystemInfo.Current;
        foreach (var i in All) i.IsSelected = i.IsAvailable && i.Tweak.IsRecommended(sys) && (!i.IsApplied || i.IsAction);
    }

    [RelayCommand]
    private void SelectMaximum()
    {
        var sys = SystemInfo.Current;
        var max = TweakCatalog.Maximum(sys).Select(t => t.Id).ToHashSet();
        foreach (var i in All) i.IsSelected = max.Contains(i.Tweak.Id) && (!i.IsApplied || i.IsAction);
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var i in All) i.IsSelected = false;
    }

    [RelayCommand]
    private async Task ApplySelectedAsync()
    {
        var chosen = All.Where(i => i.IsSelected && i.IsAvailable).Select(i => i.Tweak).ToList();
        if (chosen.Count == 0)
        {
            Status = "Ничего не выбрано.";
            return;
        }
        IsBusy = true;
        AppSettings.Current.CreateRestorePoint = CreateRestorePoint;
        AppSettings.Current.Save();
        var progress = new Progress<string>(m => { Status = m; LogLines.Add($"{DateTime.Now:HH:mm:ss}  {m}"); });
        var results = await OptimizationEngine.ApplyAsync(chosen, CreateRestorePoint, progress);
        RebootRecommended = results.Any(r => r.Success && (r.Tweak.RequiresReboot || r.Tweak.Id == "visual_fx"));
        foreach (var i in All) i.IsSelected = false;
        await RefreshAsync();
        Status = $"Готово: успешно {results.Count(r => r.Success)} из {results.Count}." + (RebootRecommended ? " Перезагрузите компьютер, чтобы все изменения вступили в силу." : "");
    }

    [RelayCommand]
    private async Task RevertItemAsync(TweakItem? item)
    {
        if (item == null || !item.Tweak.Revertible) return;
        IsBusy = true;
        try
        {
            await OptimizationEngine.RevertAsync(item.Tweak);
            LogLines.Add($"{DateTime.Now:HH:mm:ss}  Откачено: {item.Title}");
        }
        catch (Exception ex)
        {
            LogLines.Add($"{DateTime.Now:HH:mm:ss}  ✖ {item.Title}: {ex.Message}");
        }
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RevertAllAsync()
    {
        IsBusy = true;
        var progress = new Progress<string>(m => { Status = m; LogLines.Add($"{DateTime.Now:HH:mm:ss}  {m}"); });
        int n = await OptimizationEngine.RevertAllAsync(progress);
        await RefreshAsync();
        Status = $"Откачено оптимизаций: {n}. Перезагрузите компьютер для полного возврата.";
    }

    [RelayCommand]
    private async Task MakeRestorePointAsync()
    {
        IsBusy = true;
        Status = "Создаю точку восстановления…";
        var err = await RestorePoint.CreateAsync("PC Doctor: ручная точка");
        Status = err == null ? "Точка восстановления создана." : "Не удалось создать точку восстановления: " + err;
        IsBusy = false;
    }

    [RelayCommand]
    private void OpenSystemRestore() => RestorePoint.OpenSystemRestore();

    [RelayCommand]
    private void Reboot() => ResumeTask.Reboot();
}
