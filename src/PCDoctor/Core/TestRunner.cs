using PCDoctor.Core.Analysis;
using PCDoctor.Core.Benchmarks;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.Core;

public sealed class ProgressInfo
{
    public string Stage { get; init; } = "";
    public string Message { get; init; } = "";
    public double? Percent { get; init; }
}

/// <summary>Высокоуровневые сценарии тестирования.</summary>
public sealed class TestRunner
{
    private static int _busy;

    /// <summary>Идёт ли сейчас какой-либо тест (одновременные тесты искажают результаты).</summary>
    public static bool IsBusy => Volatile.Read(ref _busy) != 0;

    /// <summary>Занять «тестовый стенд». false — уже занят другим тестом.</summary>
    public static bool TryAcquire() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

    public static void Release() => Volatile.Write(ref _busy, 0);

    private readonly IProgress<ProgressInfo> _progress;
    private readonly AppSettings _settings = AppSettings.Current;
    private readonly HardwareMonitor _hw = HardwareMonitor.Instance;

    public TestRunner(IProgress<ProgressInfo> progress) => _progress = progress;

    private void Report(string stage, string msg, double? pct = null)
    {
        _progress.Report(new ProgressInfo { Stage = stage, Message = msg, Percent = pct });
        Log.Info($"[{stage}] {msg}");
    }

    /// <summary>Температуры в простое: ждём несколько секунд и усредняем.</summary>
    public async Task<(double? cpu, double? gpu)> MeasureIdleAsync(CancellationToken ct, int seconds = 8)
    {
        Report("Подготовка", $"Замер температур в простое ({seconds} с)… Не трогайте компьютер.");
        using var rec = _hw.StartRecording("idle");
        await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
        var s = rec.Stop();
        double? cpu = s.Where(x => x.CpuTemp.HasValue).Select(x => x.CpuTemp!.Value).DefaultIfEmpty().Average();
        double? gpu = s.Where(x => x.GpuTemp.HasValue).Select(x => x.GpuTemp!.Value).DefaultIfEmpty().Average();
        return (cpu > 0 ? Math.Round(cpu.Value, 1) : null, gpu > 0 ? Math.Round(gpu.Value, 1) : null);
    }

    /// <summary>Игровой тест: 3D-сцены с замером FPS + запись температур.</summary>
    public async Task<GamingTestResult> RunGamingTestAsync(string stage, CancellationToken ct)
    {
        var (cpuIdle, gpuIdle) = await MeasureIdleAsync(ct);
        int sec = _settings.SceneSeconds;
        Report(stage, $"3D-тест: 3 сцены по {sec} с. Откроется полноэкранное окно, Esc — прервать.");
        using var rec = _hw.StartRecording(stage);
        var bench = await GpuBenchLauncher.RunAsync(new[] { "raymarch", "instanced", "cpu" }, sec, 3, _settings.BenchDisplay, ct);
        var samples = rec.Stop();
        if (!bench.Success)
            throw new InvalidOperationException(bench.Error ?? "3D-тест не выполнен");

        var result = new GamingTestResult
        {
            Bench = bench,
            Samples = samples,
            Thermals = Thermals.Summarize(samples, cpuIdle, gpuIdle),
        };
        Report(stage, $"Средний FPS: {bench.AvgFps:0}, 1% low: {bench.AvgLow1:0}. CPU макс. {Fmt(result.Thermals.CpuTempMax)}, GPU макс. {Fmt(result.Thermals.GpuTempMax)}", 100);
        int hz = SystemInfo.Current.RefreshRate;
        if (hz >= 50 && bench.Scenes.Count(s => Math.Abs(s.AvgFps - hz) / hz < 0.03) >= 2)
            Report(stage, $"⚠ FPS упирается в частоту монитора ({hz} Гц) — в драйвере принудительно включена вертикальная синхронизация. Выключите её в панели NVIDIA (Управление параметрами 3D → Вертикальная синхронизация → «Использовать настройку 3D-приложения»), иначе тест не покажет реальный FPS.");
        return result;
    }

    public async Task<(ComponentReport report, CpuBenchResult bench)> TestCpuAsync(CancellationToken ct, double? cpuIdle = null)
    {
        var sys = SystemInfo.Current;
        const string stage = "Процессор";
        var progress = new Progress<string>(m => Report(stage, m));
        var bench = await CpuBenchmark.RunAsync(_settings.CpuBenchSeconds, progress, ct);
        Report(stage, $"Один поток: {bench.SingleThreadScore:0}, все потоки: {bench.MultiThreadScore:0}");

        int stress = _settings.CpuStressSeconds;
        Report(stage, $"Стресс-тест всех ядер {stress} с — проверка охлаждения…");
        using var rec = _hw.StartRecording("cpu-stress");
        using var reporter = StartTicker(stage, "Стресс CPU", stress, ct);
        await CpuBenchmark.StressAsync(TimeSpan.FromSeconds(stress), ct);
        var samples = rec.Stop();
        ct.ThrowIfCancellationRequested();

        var thermals = Thermals.Summarize(samples, cpuIdle ?? _hw.Current.CpuTemp, null, skipSec: Math.Min(20, stress / 4.0));
        var report = new ComponentReport
        {
            Key = "cpu",
            Name = "Процессор",
            Model = sys.CpuName,
            Thermals = thermals,
            Cooling = Raters.CpuCooling(thermals, sys),
            Performance = Raters.CpuPerformance(bench, thermals, sys),
            Metrics =
            {
                ["Ядра / потоки"] = $"{sys.CpuCores} / {sys.CpuThreads}",
                ["Однопоточный тест"] = $"{bench.SingleThreadScore:0}",
                ["Многопоточный тест"] = $"{bench.MultiThreadScore:0}",
                ["Макс. температура"] = Fmt(thermals.CpuTempMax),
                ["Частота под нагрузкой"] = thermals.CpuClockAvg is > 0 ? $"{thermals.CpuClockAvg:0} МГц" : "—",
            },
        };
        return (report, bench);
    }

    public async Task<ComponentReport> TestGpuAsync(CancellationToken ct, GpuBenchResult? gamingBench = null, double? gpuIdle = null)
    {
        var sys = SystemInfo.Current;
        const string stage = "Видеокарта";
        int stress = _settings.GpuStressSeconds;
        Report(stage, $"Стресс-тест видеокарты {stress} с — проверка охлаждения и стабильности частот…");
        using var rec = _hw.StartRecording("gpu-stress");
        var bench = await GpuBenchLauncher.RunAsync(new[] { "raymarch" }, stress, 0, _settings.BenchDisplay, ct);
        var samples = rec.Stop();
        if (!bench.Success && !bench.Aborted)
            Report(stage, "⚠ Стресс-тест завершился с ошибкой: " + bench.Error);

        var thermals = Thermals.Summarize(samples, null, gpuIdle ?? _hw.Current.GpuTemp, skipSec: Math.Min(20, stress / 4.0));
        var report = new ComponentReport
        {
            Key = "gpu",
            Name = "Видеокарта",
            Model = sys.GpuName,
            Thermals = thermals,
            Cooling = Raters.GpuCooling(thermals, sys),
            Performance = Raters.GpuPerformance(thermals, gamingBench ?? (bench.Success ? bench : null), sys),
            Metrics =
            {
                ["Видеопамять"] = sys.GpuVramGb > 0 ? $"{sys.GpuVramGb:0.#} ГБ" : "—",
                ["Драйвер"] = sys.GpuDriverVersion,
                ["Макс. температура"] = Fmt(thermals.GpuTempMax),
                ["Частота под нагрузкой"] = thermals.GpuClockAvg is > 0 ? $"{thermals.GpuClockAvg:0} МГц" : "—",
                ["Потребление"] = thermals.GpuPowerAvg is > 0 ? $"{thermals.GpuPowerAvg:0} Вт" : "—",
                ["FPS в стресс-тесте"] = bench.Success ? $"{bench.AvgFps:0}" : "—",
            },
        };
        return report;
    }

    public async Task<ComponentReport> TestMemoryAsync(CancellationToken ct)
    {
        var sys = SystemInfo.Current;
        const string stage = "Память";
        var progress = new Progress<string>(m => Report(stage, m));
        int speed = sys.RamConfiguredSpeed > 0 ? sys.RamConfiguredSpeed : sys.RamRatedSpeed;
        var m = await MemoryBenchmark.RunAsync(speed, sys.RamChannelsGuess, progress, ct);
        Report(stage, $"Чтение {m.ReadGBs:0.0} ГБ/с, запись {m.WriteGBs:0.0} ГБ/с, задержка {m.LatencyNs:0} нс");
        return new ComponentReport
        {
            Key = "ram",
            Name = "Оперативная память",
            Model = $"{sys.RamTotalGb:0.#} ГБ, {sys.RamModules.Count} мод., {speed} МГц",
            Performance = Raters.MemoryPerformance(m, sys),
            Metrics =
            {
                ["Объём"] = $"{sys.RamTotalGb:0.#} ГБ",
                ["Частота (работает / паспорт)"] = $"{sys.RamConfiguredSpeed} / {sys.RamRatedSpeed} МГц",
                ["Режим"] = sys.RamModules.Count >= 2 ? "Двухканальный (вероятно)" : "Одноканальный",
                ["Чтение"] = $"{m.ReadGBs:0.0} ГБ/с",
                ["Запись"] = $"{m.WriteGBs:0.0} ГБ/с",
                ["Копирование"] = $"{m.CopyGBs:0.0} ГБ/с",
                ["Задержка"] = $"{m.LatencyNs:0} нс",
            },
        };
    }

    public async Task<List<ComponentReport>> TestDisksAsync(CancellationToken ct)
    {
        var sys = SystemInfo.Current;
        var reports = new List<ComponentReport>();
        var tested = new HashSet<string>();
        var disks = sys.Disks.Where(d => d.DriveLetters.Count > 0 && d.BusType != "USB")
                             .OrderByDescending(d => d.IsSystem).ToList();
        if (disks.Count == 0)
            disks.Add(new DiskInfo { Model = "Системный диск", DriveLetters = { Environment.GetEnvironmentVariable("SystemDrive") ?? "C:" }, IsSystem = true });

        foreach (var disk in disks)
        {
            var letter = disk.DriveLetters.FirstOrDefault(l => new DriveInfo(l).IsReady);
            if (letter == null || !tested.Add(letter)) continue;
            const string stage = "Накопители";
            var progress = new Progress<string>(m => Report(stage, m));
            try
            {
                var d = await DiskBenchmark.RunAsync(letter + "\\", _settings.DiskTestMb, progress, ct);
                d.Model = disk.Model;
                d.MediaType = disk.MediaType;
                d.Health = disk.Health;
                d.Temperature = _hw.Current.DiskTemps
                    .Where(t => disk.Model.Length > 0 && (t.Name.Contains(disk.Model, StringComparison.OrdinalIgnoreCase) || disk.Model.Contains(t.Name, StringComparison.OrdinalIgnoreCase)))
                    .Select(t => (double?)t.Temp).FirstOrDefault();
                reports.Add(new ComponentReport
                {
                    Key = "disk-" + letter.TrimEnd(':'),
                    Name = $"Накопитель {letter}" + (disk.IsSystem ? " (системный)" : ""),
                    Model = $"{disk.Model} · {disk.MediaType} · {disk.SizeGb:0} ГБ",
                    Performance = Raters.DiskPerformance(d, disk),
                    Cooling = d.Temperature != null ? Raters.DiskCooling(d.Temperature) : null,
                    Metrics =
                    {
                        ["Тип"] = $"{disk.MediaType} ({disk.BusType})",
                        ["Посл. чтение"] = $"{d.SeqReadMBs:0} МБ/с",
                        ["Посл. запись"] = $"{d.SeqWriteMBs:0} МБ/с",
                        ["4K чтение"] = $"{d.Random4KReadMBs:0.0} МБ/с ({d.Random4KIops:0} IOPS)",
                        ["Свободно"] = $"{d.FreePercent:0}%",
                        ["SMART"] = disk.Health,
                    },
                });
                Report(stage, $"{letter}: чтение {d.SeqReadMBs:0} МБ/с, запись {d.SeqWriteMBs:0} МБ/с, 4K {d.Random4KIops:0} IOPS");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Report(stage, $"⚠ Не удалось протестировать {letter}: {ex.Message}");
            }
        }
        return reports;
    }

    /// <summary>Периодически сообщает прогресс длительной операции.</summary>
    private IDisposable StartTicker(string stage, string label, int totalSeconds, CancellationToken ct)
    {
        var start = DateTime.Now;
        var timer = new System.Threading.Timer(_ =>
        {
            if (ct.IsCancellationRequested) return;
            double el = (DateTime.Now - start).TotalSeconds;
            var s = _hw.Current;
            Report(stage, $"{label}: {el:0}/{totalSeconds} с · CPU {Fmt(s.CpuTemp)} {s.CpuClock:0} МГц · GPU {Fmt(s.GpuTemp)}",
                Math.Min(100, el / totalSeconds * 100));
        }, null, 5000, 5000);
        return timer;
    }

    public static string Fmt(double? t) => t.HasValue ? $"{t:0} °C" : "—";
}

public static class SessionStore
{
    public static TestSession? LoadCurrent() => Json.Load<TestSession>(AppPaths.CurrentSessionFile);

    public static void SaveCurrent(TestSession s) => Json.Save(AppPaths.CurrentSessionFile, s);

    public static void ClearCurrent()
    {
        try { File.Delete(AppPaths.CurrentSessionFile); } catch { }
    }

    public static void Archive(TestSession s) => Json.Save(Path.Combine(AppPaths.SessionsDir, $"session-{s.Id}.json"), s);

    public static List<TestSession> History()
    {
        var list = new List<TestSession>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(AppPaths.SessionsDir, "session-*.json").OrderByDescending(f => f).Take(30))
            {
                var s = Json.Load<TestSession>(f);
                if (s != null) list.Add(s);
            }
        }
        catch { /* ignore */ }
        return list;
    }

    /// <summary>Последний результат отдельного игрового теста (для страницы «Результаты»).</summary>
    public static TestSession? Latest() => LoadCurrent() is { } c && (c.Before != null || c.After != null) ? c : History().FirstOrDefault();
}
