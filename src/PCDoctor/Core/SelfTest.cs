using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using PCDoctor.Core.Benchmarks;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Optimization;
using PCDoctor.Core.Services;

namespace PCDoctor.Core;

/// <summary>
/// Самопроверка: PCDoctor.exe --selftest [--out report.txt] [--gpu]
/// Открывает все страницы интерфейса, собирает ошибки привязок/XAML, проверяет
/// сбор сведений, датчики, состояние твиков (только чтение) и короткие бенчмарки.
/// Ничего в системе не меняет. Код выхода = число ошибок.
/// </summary>
public static class SelfTest
{
    private static readonly StringBuilder Report = new();
    private static int _failures;

    private sealed class BindingErrorListener : TraceListener
    {
        public readonly List<string> Errors = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (message != null) lock (Errors) Errors.Add(message);
        }
    }

    private static void Ok(string msg) => Report.AppendLine("[OK]   " + msg);
    private static void Fail(string msg) { _failures++; Report.AppendLine("[FAIL] " + msg); }
    private static void Info(string msg) => Report.AppendLine("       " + msg);

    private static void Check(string name, Action a)
    {
        try { a(); Ok(name); }
        catch (Exception ex) { Fail($"{name}: {ex.GetType().Name}: {ex.Message}"); }
    }

    public static int Run(string[] args)
    {
        string outPath = Path.Combine(AppPaths.DataDir, "selftest.txt");
        int i = Array.IndexOf(args, "--out");
        if (i >= 0 && i + 1 < args.Length) outPath = args[i + 1];
        bool gpu = args.Contains("--gpu");

        Report.AppendLine($"PC Doctor self-test {DateTime.Now:yyyy-MM-dd HH:mm:ss}, OS {Environment.OSVersion}, {Environment.ProcessorCount} threads");

        // ---------- Сведения о системе
        Check("SystemInfo", () =>
        {
            var s = SystemInfo.Current;
            Info($"CPU: {s.CpuName} ({s.CpuCores}C/{s.CpuThreads}T, {s.CpuBaseMhz} MHz)");
            Info($"GPU: {s.GpuName}, VRAM {s.GpuVramGb} GB, driver {s.GpuDriverVersion} {s.GpuDriverDate:yyyy-MM-dd}");
            Info($"RAM: {s.RamTotalGb} GB, modules {s.RamModules.Count}, {s.RamConfiguredSpeed}/{s.RamRatedSpeed} MHz");
            Info($"Board: {s.Motherboard}, BIOS {s.BiosVersion}");
            Info($"OS: {s.OsName} {s.OsDisplayVersion} build {s.OsBuild}");
            Info($"Display: {s.DisplayResolution} @ {s.RefreshRate} Hz; power plan: {s.ActivePowerPlan}");
            foreach (var d in s.Disks) Info($"Disk: {d.Model} {d.MediaType} {d.BusType} {d.SizeGb} GB [{string.Join(",", d.DriveLetters)}] system={d.IsSystem} health={d.Health}");
            if (string.IsNullOrEmpty(s.CpuName)) throw new Exception("CPU name empty");
            if (s.OsBuild < 10240) throw new Exception("OS build not detected");
        });

        // ---------- Датчики
        Check("HardwareMonitor", () =>
        {
            var hw = HardwareMonitor.Instance;
            hw.Start();
            Thread.Sleep(4000);
            var c = hw.Current;
            Info($"open={hw.IsOpen} err={hw.InitError} cpuTemp={c.CpuTemp} cpuLoad={c.CpuLoad} cpuClock={c.CpuClock} gpuTemp={c.GpuTemp} gpuLoad={c.GpuLoad} ram={c.RamLoad}% used={c.RamUsedGb}");
            if (c.CpuLoad == null) throw new Exception("CPU load unavailable");
        });

        Check("Recorder + Thermals.Summarize", () =>
        {
            using var rec = HardwareMonitor.Instance.StartRecording("selftest");
            Thread.Sleep(2500);
            var samples = rec.Stop();
            var sum = Analysis.Thermals.Summarize(samples);
            Info($"samples={samples.Count} cpuLoadAvg={sum.CpuLoadAvg}");
            if (samples.Count == 0) throw new Exception("no samples recorded");
        });

        // ---------- Твики: только чтение состояния
        foreach (var t in TweakCatalog.All)
        {
            Check($"Tweak state: {t.Id}", () =>
            {
                var applied = t.IsApplied();
                var na = t.NotApplicableReason(SystemInfo.Current);
                Info($"{t.Id}: applied={applied} recommended={t.IsRecommended(SystemInfo.Current)} na={na}");
            });
        }
        Check("Presets", () => Info($"recommended={TweakCatalog.Recommended(SystemInfo.Current).Count()} maximum={TweakCatalog.Maximum(SystemInfo.Current).Count()}"));
        Check("StartupManager.List", () => Info($"startup items: {StartupManager.List().Count}"));
        Check("PowerPlan active GUID", () => Info($"active={PowerPlanTweak.ActiveSchemeGuid()}"));

        // ---------- Короткие бенчмарки
        Check("CpuBenchmark", () =>
        {
            var r = CpuBenchmark.RunAsync(1, null, CancellationToken.None).GetAwaiter().GetResult();
            Info($"single={r.SingleThreadScore} multi={r.MultiThreadScore}");
            if (r.SingleThreadScore <= 0) throw new Exception("zero score");
        });
        Check("MemoryBenchmark", () =>
        {
            var r = MemoryBenchmark.RunAsync(2133, 2, null, CancellationToken.None).GetAwaiter().GetResult();
            Info($"read={r.ReadGBs} write={r.WriteGBs} copy={r.CopyGBs} latency={r.LatencyNs}ns");
            if (r.ReadGBs <= 0) throw new Exception("zero bandwidth");
        });
        Check("DiskBenchmark", () =>
        {
            var drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";
            var r = DiskBenchmark.RunAsync(drive, 128, null, CancellationToken.None).GetAwaiter().GetResult();
            Info($"seqR={r.SeqReadMBs} seqW={r.SeqWriteMBs} 4k={r.Random4KIops} IOPS free={r.FreePercent}%");
            if (r.SeqReadMBs <= 0) throw new Exception("zero speed");
        });
        Check("Analyzers", () =>
        {
            var sys = SystemInfo.Current;
            var t = new Models.ThermalSummary { CpuTempMax = 82, CpuTempAvg = 78, CpuClockAvg = 3500, GpuTempMax = 76, GpuTempAvg = 72, GpuClockAvg = 1850 };
            var a = Analysis.Raters.CpuCooling(t, sys);
            var b = Analysis.Raters.GpuCooling(t, sys);
            var m = Analysis.Raters.MemoryPerformance(new Models.MemoryBenchResult { ReadGBs = 20, TheoreticalGBs = 34 }, sys);
            Info($"cpuCooling={a.Score} gpuCooling={b.Score} mem={m.Score}");
        });
        Check("FpsPredictor", () =>
        {
            var cfg = Analysis.FpsPredictor.FromSystem(SystemInfo.Current);
            var preds = Analysis.FpsPredictor.PredictAll(cfg);
            Info($"gpu={cfg.GpuName}({cfg.GpuIndex}) cpu={cfg.CpuName}({cfg.CpuIndex}) games={preds.Count}");
            foreach (var p in preds.Take(3)) Info($"{p.Game.Name}: {string.Join("/", p.Presets.Select(x => x.Fps))}");
            if (preds.Any(p => p.Presets.Any(x => double.IsNaN(x.Fps) || x.Fps <= 0))) throw new Exception("bad prediction");
        });
        Check("ReportBuilder", () =>
        {
            var html = ReportBuilder.Build(new Models.TestSession());
            if (!html.Contains("</html>")) throw new Exception("bad html");
        });

        if (gpu)
        {
            Check("GPU bench (process)", () =>
            {
                var r = GpuBenchLauncher.RunAsync(new[] { "raymarch", "instanced", "cpu" }, 3, 1, BenchDisplayMode.Windowed720p, CancellationToken.None).GetAwaiter().GetResult();
                Info($"success={r.Success} renderer={r.Renderer} gl={r.GlVersion} fps={r.AvgFps:0.0} err={r.Error}");
                if (!r.Success) throw new Exception(r.Error ?? "failed");
            });
        }

        // ---------- Интерфейс
        RunUi();

        Report.AppendLine(_failures == 0 ? "RESULT: PASS" : $"RESULT: {_failures} FAILURE(S)");
        File.WriteAllText(outPath, Report.ToString(), Encoding.UTF8);
        Console.WriteLine(Report.ToString());
        HardwareMonitor.Instance.Dispose();
        return _failures;
    }

    private static void RunUi()
    {
        var listener = new BindingErrorListener();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        PresentationTraceSources.ResourceDictionarySource.Listeners.Add(listener);
        PresentationTraceSources.ResourceDictionarySource.Switch.Level = SourceLevels.Error;

        var pages = new[]
        {
            typeof(Views.Pages.DashboardPage), typeof(Views.Pages.WizardPage), typeof(Views.Pages.ComponentsPage),
            typeof(Views.Pages.OptimizationPage), typeof(Views.Pages.StartupPage), typeof(Views.Pages.MonitorPage),
            typeof(Views.Pages.GameFpsPage), typeof(Views.Pages.PredictionPage), typeof(Views.Pages.ResultsPage), typeof(Views.Pages.SettingsPage),
        };

        try
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            app.DispatcherUnhandledException += (_, e) =>
            {
                Fail("UI exception: " + e.Exception);
                e.Handled = true;
            };
            App.ApplyTheme("Dark");
            MainWindow? window = null;
            Check("MainWindow create/show", () =>
            {
                window = new MainWindow();
                window.Show();
            });
            if (window == null) return;

            void Pump(int ms)
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
            }

            Pump(1500);
            foreach (var p in pages)
            {
                int before;
                lock (listener.Errors) before = listener.Errors.Count;
                Check($"Page {p.Name}", () =>
                {
                    window.Navigate(p);
                    Pump(1200);
                });
                lock (listener.Errors)
                {
                    foreach (var e in listener.Errors.Skip(before).Distinct())
                        Fail($"Binding/XAML ({p.Name}): {e}");
                }
            }

            // Тема: переключение светлая/тёмная не должно падать
            Check("Theme switch", () =>
            {
                App.ApplyTheme("Light");
                Pump(300);
                App.ApplyTheme("Dark");
                Pump(300);
            });

            // Скриншоты страниц для визуальной проверки
            Check("Screenshots", () =>
            {
                var dir = Path.Combine(AppPaths.DataDir, "selftest-shots");
                Directory.CreateDirectory(dir);
                foreach (var p in pages)
                {
                    window.Navigate(p);
                    Pump(800);
                    Snapshot(window, Path.Combine(dir, p.Name + ".png"));
                }
                Info("screenshots: " + dir);
            });

            window.Close();
            app.Shutdown();
        }
        catch (Exception ex)
        {
            Fail("UI: " + ex);
        }
    }

    private static void Snapshot(Window w, string path)
    {
        var src = PresentationSource.FromVisual(w);
        double dpi = 96 * (src?.CompositionTarget?.TransformToDevice.M11 ?? 1);
        var root = (FrameworkElement)w.Content;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(root.ActualWidth * dpi / 96), (int)(root.ActualHeight * dpi / 96), dpi, dpi, System.Windows.Media.PixelFormats.Pbgra32);
        // Подложка: окно может быть прозрачным (Mica)
        var dv = new System.Windows.Media.DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = Application.Current.TryFindResource("ApplicationBackgroundBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Black;
            dc.DrawRectangle(bg, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        bmp.Render(root);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
