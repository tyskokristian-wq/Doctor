using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctor.Core.Services;
using PCDoctor.Core.Hardware;
using PCDoctor.Helpers;

namespace PCDoctor.ViewModels;

public sealed partial class InfoRow : ObservableObject
{
    public string Label { get; init; } = "";
    [ObservableProperty] private string _value = "";
}

public sealed partial class DashboardViewModel : ObservableObject
{
    public static DashboardViewModel Instance { get; } = new();

    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private string _cpuName = "…";
    [ObservableProperty] private string _gpuName = "…";
    [ObservableProperty] private string _ramText = "…";
    [ObservableProperty] private string _osText = "…";
    [ObservableProperty] private string _boardText = "…";
    [ObservableProperty] private string _diskText = "…";
    [ObservableProperty] private string _displayText = "…";
    [ObservableProperty] private string _powerPlan = "…";

    [ObservableProperty] private string _cpuTemp = "—";
    [ObservableProperty] private string _cpuLoad = "—";
    [ObservableProperty] private string _cpuClock = "—";
    [ObservableProperty] private string _gpuTemp = "—";
    [ObservableProperty] private string _gpuLoad = "—";
    [ObservableProperty] private string _gpuClock = "—";
    [ObservableProperty] private string _ramLoad = "—";
    [ObservableProperty] private string _ramUsed = "—";
    [ObservableProperty] private Brush _cpuTempBrush = Palette.Unknown;
    [ObservableProperty] private Brush _gpuTempBrush = Palette.Unknown;
    [ObservableProperty] private bool _cpuSensorMissing;

    public ObservableCollection<string> Hints { get; } = new();

    [ObservableProperty] private string _pawnIoStatus = "";

    [RelayCommand]
    private async Task InstallPawnIo()
    {
        var ok = await PawnIoInstaller.DownloadAndRunAsync(new Progress<string>(m => PawnIoStatus = m));
        PawnIoStatus = ok ? "PawnIO установлен. Перезапустите PC Doctor, чтобы включить датчики процессора." : PawnIoStatus;
    }

    private DashboardViewModel()
    {
        HardwareMonitor.Instance.Updated += OnSensors;
        _ = LoadAsync();
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        var s = await SystemInfo.LoadAsync();
        CpuName = $"{s.CpuName}";
        GpuName = $"{s.GpuName}" + (s.GpuVramGb > 0 ? $" · {s.GpuVramGb:0.#} ГБ" : "");
        var speed = s.RamConfiguredSpeed > 0 ? s.RamConfiguredSpeed : s.RamRatedSpeed;
        RamText = $"{s.RamTotalGb:0.#} ГБ · {s.RamModules.Count} мод." + (speed > 0 ? $" · {speed} МГц" : "") +
                  (s.RamRatedSpeed > s.RamConfiguredSpeed && s.RamConfiguredSpeed > 0 ? $" (паспорт {s.RamRatedSpeed})" : "");
        OsText = $"{s.OsName} {s.OsDisplayVersion} (сборка {s.OsBuild})";
        BoardText = string.IsNullOrWhiteSpace(s.Motherboard) ? "—" : $"{s.Motherboard} · BIOS {s.BiosVersion}";
        DiskText = string.Join("\n", s.Disks.Select(d => $"{d.Model} · {d.MediaType} · {d.SizeGb:0} ГБ" +
                                                         (d.DriveLetters.Count > 0 ? $" ({string.Join(", ", d.DriveLetters)})" : "")));
        DisplayText = string.IsNullOrEmpty(s.DisplayResolution) ? "—" : s.DisplayResolution + (s.RefreshRate > 1 ? $" @ {s.RefreshRate} Гц" : "");
        PowerPlan = s.ActivePowerPlan;

        Hints.Clear();
        if (s.RamModules.Count == 1)
            Hints.Add("Память работает в одноканальном режиме — второй модуль даст заметный прирост FPS.");
        if (s.RamRatedSpeed > s.RamConfiguredSpeed && s.RamConfiguredSpeed > 0)
            Hints.Add($"Память работает на {s.RamConfiguredSpeed} МГц вместо {s.RamRatedSpeed} — включите XMP в BIOS.");
        if (s.SystemDisk?.MediaType == "HDD")
            Hints.Add("Windows установлена на HDD — переход на SSD сильно уменьшит загрузки и фризы.");
        if (s.IsDiscreteGpu && s.GpuDriverDate is { } d && (DateTime.Now - d).TotalDays > 180)
            Hints.Add($"Драйвер видеокарты от {d:dd.MM.yyyy} — пора обновить.");
        if (s.RefreshRate > 1 && s.RefreshRate < 60)
            Hints.Add($"Частота обновления монитора {s.RefreshRate} Гц — проверьте настройки дисплея.");
        if (s.SystemDriveFreePercent() < 10)
            Hints.Add("На системном диске меньше 10% свободного места.");
        IsLoading = false;
    }

    private void OnSensors(SensorSnapshot s)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            CpuTemp = s.CpuTemp.HasValue ? $"{s.CpuTemp:0} °C" : "—";
            CpuLoad = s.CpuLoad.HasValue ? $"{s.CpuLoad:0}%" : "—";
            CpuClock = s.CpuClock.HasValue ? $"{s.CpuClock:0} МГц" : "—";
            GpuTemp = s.GpuTemp.HasValue ? $"{s.GpuTemp:0} °C" : "—";
            GpuLoad = s.GpuLoad.HasValue ? $"{s.GpuLoad:0}%" : "—";
            GpuClock = s.GpuClock.HasValue ? $"{s.GpuClock:0} МГц" : "—";
            RamLoad = s.RamLoad.HasValue ? $"{s.RamLoad:0}%" : "—";
            RamUsed = s.RamUsedGb.HasValue ? $"{s.RamUsedGb:0.0} ГБ занято" : "";
            CpuTempBrush = Palette.ForTemp(s.CpuTemp, 75, 88);
            GpuTempBrush = Palette.ForTemp(s.GpuTemp, 75, 84);
            CpuSensorMissing = HardwareMonitor.Instance.IsOpen && !s.CpuTemp.HasValue;
        });
    }
}
