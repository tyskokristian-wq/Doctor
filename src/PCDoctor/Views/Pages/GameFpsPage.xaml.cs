using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCDoctor.Core;
using PCDoctor.Core.Analysis;
using PCDoctor.Core.Benchmarks;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Services;
using PCDoctor.Helpers;

namespace PCDoctor.Views.Pages;

public partial class GameFpsPage : Page
{
    private CancellationTokenSource? _cts;

    private sealed class CaptureRow
    {
        public string Title { get; init; } = "";
        public string Subtitle { get; init; } = "";
        public string Avg { get; init; } = "";
        public string Low1 { get; init; } = "";
        public string Low01 { get; init; } = "";
        public string Delta { get; init; } = "";
        public Brush DeltaBrush { get; init; } = Palette.Unknown;
    }

    public GameFpsPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RefreshProcesses();
            ShowCaptures();
            if (!string.IsNullOrEmpty(AppSettings.Current.LastGameProcess)) ProcessBox.Text = AppSettings.Current.LastGameProcess;
            StatusText.Text = PresentMonCapture.FindExe() == null
                ? "PresentMon будет скачан автоматически при первом замере (несколько МБ, официальный github.com/GameTechDev/PresentMon)."
                : "Запустите игру, выберите её процесс и нажмите «Начать замер», затем переключитесь в игру.";
        };
    }

    private void OnRefreshProcesses(object sender, RoutedEventArgs e) => RefreshProcesses();

    private void RefreshProcesses()
    {
        var text = ProcessBox.Text;
        var names = Process.GetProcesses()
            .Where(p => { try { return p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId; } catch { return false; } })
            .Select(p => p.ProcessName + ".exe")
            .Where(n => !new[] { "explorer.exe", "TextInputHost.exe", "ApplicationFrameHost.exe", "SystemSettings.exe" }.Contains(n, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();
        ProcessBox.ItemsSource = names;
        ProcessBox.Text = text;
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        var process = ProcessBox.Text?.Trim() ?? "";
        if (process.Length == 0)
        {
            StatusText.Text = "Укажите процесс игры.";
            return;
        }
        if (!process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) process += ".exe";
        AppSettings.Current.LastGameProcess = process;
        AppSettings.Current.Save();

        int seconds = int.Parse((string)((ComboBoxItem)DurationBox.SelectedItem).Tag);
        int delay = int.Parse((string)((ComboBoxItem)DelayBox.SelectedItem).Tag);
        string label = string.IsNullOrWhiteSpace(LabelBox.Text) ? "Замер" : LabelBox.Text.Trim();

        if (!TestRunner.TryAcquire())
        {
            StatusText.Text = "Сейчас идёт другой тест — дождитесь его окончания.";
            return;
        }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        StartButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        Bar.Visibility = Visibility.Visible;
        try
        {
            var exe = PresentMonCapture.FindExe() ?? await PresentMonCapture.DownloadAsync(new Progress<string>(m => StatusText.Text = m), ct);

            for (int i = delay; i > 0; i--)
            {
                StatusText.Text = $"Переключитесь в игру! Замер начнётся через {i} с…";
                Bar.IsIndeterminate = true;
                await Task.Delay(1000, ct);
            }
            Bar.IsIndeterminate = false;
            using var rec = HardwareMonitor.Instance.StartRecording("game");
            var captureTask = PresentMonCapture.CaptureAsync(exe, process, seconds, ct);
            var start = DateTime.Now;
            while (!captureTask.IsCompleted)
            {
                var el = (DateTime.Now - start).TotalSeconds;
                Bar.Value = Math.Min(100, el / seconds * 100);
                var s = HardwareMonitor.Instance.Current;
                StatusText.Text = $"Идёт замер {process}: {el:0}/{seconds} с · CPU {TestRunner.Fmt(s.CpuTemp)} · GPU {TestRunner.Fmt(s.GpuTemp)} {s.GpuLoad:0}%";
                await Task.WhenAny(captureTask, Task.Delay(500, ct));
            }
            var stats = await captureTask;
            var samples = rec.Stop();

            var list = PresentMonCapture.LoadCaptures();
            list.Add(new GameCapture { Label = label, Process = process, Stats = stats, Thermals = Thermals.Summarize(samples) });
            PresentMonCapture.SaveCaptures(list);
            StatusText.Text = $"Готово: {stats.AvgFps:0} FPS в среднем, 1% low {stats.Low1Fps:0}, 0.1% low {stats.Low01Fps:0}.";
            if (label.StartsWith("До", StringComparison.OrdinalIgnoreCase)) LabelBox.SelectedIndex = 1;
            ShowCaptures();
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Замер отменён.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка: " + ex.Message;
            Log.Error("Замер FPS в игре", ex);
        }
        finally
        {
            TestRunner.Release();
            StartButton.IsEnabled = true;
            CancelButton.IsEnabled = false;
            Bar.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnClear(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Удалить все сохранённые замеры?", "PC Doctor", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        PresentMonCapture.SaveCaptures(new());
        ShowCaptures();
    }

    private void ShowCaptures()
    {
        var list = PresentMonCapture.LoadCaptures();
        var rows = new List<CaptureRow>();
        foreach (var c in list.OrderByDescending(c => c.Time))
        {
            // Сравниваем с самым первым замером той же игры
            var first = list.Where(x => x.Process.Equals(c.Process, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Time).First();
            double delta = first == c || first.Stats.AvgFps <= 0 ? double.NaN : (c.Stats.AvgFps - first.Stats.AvgFps) / first.Stats.AvgFps * 100;
            rows.Add(new CaptureRow
            {
                Title = $"{c.Label} — {c.Process}",
                Subtitle = $"{c.Time:dd.MM.yyyy HH:mm} · {c.Stats.DurationSec:0} с · {c.Stats.Frames} кадров · CPU {TestRunner.Fmt(c.Thermals.CpuTempMax)} · GPU {TestRunner.Fmt(c.Thermals.GpuTempMax)}",
                Avg = $"{c.Stats.AvgFps:0.0}",
                Low1 = $"{c.Stats.Low1Fps:0.0}",
                Low01 = $"{c.Stats.Low01Fps:0.0}",
                Delta = double.IsNaN(delta) ? "база" : $"{delta:+0.0;-0.0;0}%",
                DeltaBrush = double.IsNaN(delta) || Math.Abs(delta) < 1 ? Palette.Unknown : delta > 0 ? Palette.Excellent : Palette.Critical,
            });
        }
        CapturesList.ItemsSource = rows;
    }
}
