using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctor.Core;
using PCDoctor.Core.Analysis;
using PCDoctor.Core.Hardware;
using PCDoctor.Helpers;

namespace PCDoctor.ViewModels;

public sealed class FpsCell
{
    public string Text { get; init; } = "";
    public string Sub { get; init; } = "";
    public Brush Brush { get; init; } = Palette.Unknown;
    public bool IsRecommended { get; init; }

    public static Brush ForFps(double fps) => fps >= 60 ? Palette.Excellent : fps >= 45 ? Palette.Good : fps >= 30 ? Palette.Fair : Palette.Critical;
}

public sealed class GameRow
{
    public string Name { get; init; } = "";
    public string Genre { get; init; } = "";
    public FpsCell[] Cells { get; init; } = Array.Empty<FpsCell>();
    public string Verdict { get; init; } = "";
    public Brush VerdictBrush { get; init; } = Palette.Unknown;
    public string Bottleneck { get; init; } = "";
    public List<string> Notes { get; init; } = new();
    public bool Unofficial { get; init; }
    public string Warning { get; init; } = "";
    public string? Delta { get; init; }
}

public sealed partial class PredictionViewModel : ObservableObject
{
    public static PredictionViewModel Instance { get; } = new();

    public ObservableCollection<GameRow> Rows { get; } = new();
    public List<HardwareEntry> GpuOptions { get; } = GameDatabase.Gpus.OrderBy(g => g.Index).ToList();
    public List<HardwareEntry> CpuOptions { get; } = GameDatabase.Cpus.OrderBy(c => c.Index).ToList();
    public List<int> RamSpeeds { get; } = new() { 2133, 2400, 2666, 2933, 3000, 3200, 3600, 4000, 4800, 5600, 6000, 6400 };
    public List<int> RamSizes { get; } = new() { 4, 8, 12, 16, 24, 32, 48, 64 };

    [ObservableProperty] private HardwareEntry? _selectedGpu;
    [ObservableProperty] private HardwareEntry? _selectedCpu;
    [ObservableProperty] private int _ramMhz = 2400;
    [ObservableProperty] private int _ramGb = 16;
    [ObservableProperty] private bool _dualChannel = true;
    [ObservableProperty] private int _resolutionIndex;
    [ObservableProperty] private bool _upscaling;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _detected = "";
    [ObservableProperty] private bool _isWhatIf;
    [ObservableProperty] private string _detectWarning = "";

    private PredictionConfig _base = new();
    private bool _loading;

    private PredictionViewModel() => _ = LoadAsync();

    public async Task LoadAsync()
    {
        var sys = await SystemInfo.LoadAsync();
        _base = FpsPredictor.FromSystem(sys, SessionStore.Latest());
        _loading = true;
        SelectedGpu = GpuOptions.FirstOrDefault(g => g.Name == _base.GpuName) ?? GpuOptions.OrderBy(g => Math.Abs(g.Index - _base.GpuIndex)).First();
        SelectedCpu = CpuOptions.FirstOrDefault(c => c.Name == _base.CpuName) ?? CpuOptions.OrderBy(c => Math.Abs(c.Index - _base.CpuIndex)).First();
        // Не опознанное железо: ближайшая модель становится «вашим ПК», а не режимом «что если»
        if (!_base.GpuRecognized)
        {
            _base.GpuName = SelectedGpu.Name;
            _base.GpuIndex = SelectedGpu.Index;
        }
        if (!_base.CpuRecognized)
        {
            _base.CpuName = SelectedCpu.Name;
            _base.CpuIndex = SelectedCpu.Index;
        }
        RamMhz = RamSpeeds.OrderBy(s => Math.Abs(s - _base.RamMhz)).First();
        RamGb = RamSizes.OrderBy(s => Math.Abs(s - _base.RamGb)).First();
        DualChannel = _base.DualChannel;
        ResolutionIndex = (int)_base.Resolution;
        Upscaling = false;
        _loading = false;

        var sysNow = SystemInfo.Current;
        Detected = $"Определено: {(_base.GpuRecognized ? _base.GpuName : sysNow.GpuName)} ({_base.VramGb:0.#} ГБ) · {(_base.CpuRecognized ? _base.CpuName : sysNow.CpuName.Trim())} ({_base.CpuThreads} потоков) · " +
                   $"{_base.RamGb:0} ГБ ОЗУ {_base.RamMhz} МГц, {(_base.DualChannel ? "2 канала" : "1 канал")}";
        DetectWarning = !_base.GpuRecognized || !_base.CpuRecognized
            ? $"Не удалось точно опознать {(!_base.GpuRecognized ? "видеокарту" : "процессор")} — взята ближайшая по производительности модель. Выберите свою вручную, иначе прогноз будет неточным."
            : "";
        Recalculate();
    }

    partial void OnSelectedGpuChanged(HardwareEntry? value) => Recalculate();
    partial void OnSelectedCpuChanged(HardwareEntry? value) => Recalculate();
    partial void OnRamMhzChanged(int value) => Recalculate();
    partial void OnRamGbChanged(int value) => Recalculate();
    partial void OnDualChannelChanged(bool value) => Recalculate();
    partial void OnResolutionIndexChanged(int value) => Recalculate();
    partial void OnUpscalingChanged(bool value) => Recalculate();
    partial void OnFilterChanged(string value) => Recalculate();

    private PredictionConfig Current()
    {
        var c = _base.Clone();
        if (SelectedGpu != null && SelectedGpu.Name != _base.GpuName)
        {
            c.GpuName = SelectedGpu.Name;
            c.GpuIndex = SelectedGpu.Index;
            c.VramGb = SelectedGpu.VramGb;
        }
        if (SelectedCpu != null && SelectedCpu.Name != _base.CpuName)
        {
            c.CpuName = SelectedCpu.Name;
            c.CpuIndex = SelectedCpu.Index;
            c.CpuThreads = SelectedCpu.Threads;
        }
        c.RamMhz = RamMhz;
        c.RamGb = RamGb;
        c.DualChannel = DualChannel;
        c.Resolution = (Resolution)Math.Clamp(ResolutionIndex, 0, 2);
        c.Upscaling = Upscaling;
        return c;
    }

    private void Recalculate()
    {
        if (_loading) return;
        var cfg = Current();
        var baseline = _base.Clone();
        baseline.Resolution = cfg.Resolution;
        baseline.Upscaling = cfg.Upscaling;
        IsWhatIf = cfg.GpuName != _base.GpuName || cfg.CpuName != _base.CpuName || cfg.RamMhz != RamSpeeds.OrderBy(s => Math.Abs(s - _base.RamMhz)).First()
                   || cfg.RamGb != RamSizes.OrderBy(s => Math.Abs(s - _base.RamGb)).First() || cfg.DualChannel != _base.DualChannel;

        var preds = FpsPredictor.PredictAll(cfg);
        var basePreds = IsWhatIf ? FpsPredictor.PredictAll(baseline) : null;

        Rows.Clear();
        for (int i = 0; i < preds.Count; i++)
        {
            var p = preds[i];
            if (Filter.Length > 0 && !p.Game.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase)) continue;
            string? delta = null;
            if (basePreds != null)
            {
                var b = basePreds[i].Presets[(int)Preset.Medium].Fps;
                var a = p.Presets[(int)Preset.Medium].Fps;
                if (b > 0) delta = $"{(a - b) / b * 100:+0;-0;0}% к вашему ПК (средние)";
            }
            Rows.Add(new GameRow
            {
                Name = p.Game.Name,
                Genre = p.Game.Genre,
                Cells = p.Presets.Select(x => new FpsCell
                {
                    Text = $"{x.Fps:0}",
                    Sub = $"1% low {x.Low1:0}" + (x.VramShort ? "\nмало VRAM" : ""),
                    Brush = FpsCell.ForFps(x.Fps),
                    IsRecommended = p.Recommended == x.Preset,
                }).ToArray(),
                Verdict = p.Verdict,
                VerdictBrush = p.Recommended == null ? Palette.Critical : FpsCell.ForFps(p.Presets[(int)p.Recommended].Fps),
                Bottleneck = p.Bottleneck,
                Notes = p.Notes,
                Unofficial = p.Game.Unofficial,
                Warning = p.Game.Warning,
                Delta = delta,
            });
        }

        int total = preds.Count;
        int comfy = preds.Count(p => p.Recommended != null && p.Presets[(int)p.Recommended].Fps >= 60);
        int cpuLimited = preds.Count(p => p.Bottleneck == "Процессор");
        int vram = preds.Count(p => p.Bottleneck == "Видеопамять");
        Summary = $"Комфортно (60+ FPS) — {comfy} из {total} игр. Упор в процессор — {cpuLimited}, в видеокарту — {total - cpuLimited - vram}, в видеопамять — {vram}.";
    }

    [RelayCommand]
    private async Task ResetAsync() => await LoadAsync();
}
