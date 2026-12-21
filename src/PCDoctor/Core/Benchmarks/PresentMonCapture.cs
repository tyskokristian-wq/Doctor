using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Benchmarks;

public sealed class GameCapture
{
    public DateTime Time { get; set; } = DateTime.Now;
    public string Label { get; set; } = "";
    public string Process { get; set; } = "";
    public SceneResult Stats { get; set; } = new();
    public ThermalSummary Thermals { get; set; } = new();
}

/// <summary>
/// Замер FPS в реальной игре через Intel PresentMon (открытая утилита, читает события DXGI/D3D/Vulkan через ETW).
/// </summary>
public static class PresentMonCapture
{
    public static string DefaultPath => Path.Combine(AppPaths.ToolsDir, "PresentMon.exe");

    public static string? FindExe()
    {
        var custom = AppSettings.Current.PresentMonPath;
        if (!string.IsNullOrEmpty(custom) && File.Exists(custom)) return custom;
        if (File.Exists(DefaultPath)) return DefaultPath;
        var local = Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");
        return File.Exists(local) ? local : null;
    }

    /// <summary>Скачивает консольную версию PresentMon с GitHub (официальный репозиторий GameTechDev).</summary>
    public static async Task<string> DownloadAsync(IProgress<string>? progress, CancellationToken ct)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PCDoctor/1.0");
        progress?.Report("Ищу последнюю версию PresentMon…");
        var json = await http.GetStringAsync("https://api.github.com/repos/GameTechDev/PresentMon/releases/latest", ct);
        using var doc = JsonDocument.Parse(json);
        string? url = null;
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            // Нужна консольная x64-версия: PresentMon-X.Y.Z-x64.exe
            if (name.StartsWith("PresentMon", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-x64.exe", StringComparison.OrdinalIgnoreCase))
            {
                url = asset.GetProperty("browser_download_url").GetString();
                break;
            }
        }
        if (url == null) throw new InvalidOperationException("В последнем релизе PresentMon не найден консольный exe. Скачайте его вручную с github.com/GameTechDev/PresentMon и укажите путь в настройках.");
        progress?.Report("Скачиваю PresentMon…");
        var bytes = await http.GetByteArrayAsync(url, ct);
        await File.WriteAllBytesAsync(DefaultPath, bytes, ct);
        return DefaultPath;
    }

    public static async Task<SceneResult> CaptureAsync(string exe, string processName, int seconds, CancellationToken ct)
    {
        try
        {
            return await CaptureOnceAsync(exe, processName, seconds, " --session_name PCDoctor --stop_existing_session", ct);
        }
        catch (NoOutputException) when (!ct.IsCancellationRequested)
        {
            // Старые/новые версии PresentMon могут не знать флагов сессии — пробуем без них
            return await CaptureOnceAsync(exe, processName, seconds, "", ct);
        }
    }

    private static async Task<SceneResult> CaptureOnceAsync(string exe, string processName, int seconds, string extra, CancellationToken ct)
    {
        var csv = Path.Combine(Path.GetTempPath(), $"pcdoctor-pm-{Guid.NewGuid():N}.csv");
        var args = $"--process_name \"{processName}\" --output_file \"{csv}\" --timed {seconds} --terminate_after_timed" + extra;
        var psi = new System.Diagnostics.ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
        };
        string err;
        using (var p = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить PresentMon"))
        {
            var errTask = p.StandardError.ReadToEndAsync();
            _ = p.StandardOutput.ReadToEndAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(seconds + 30));
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                try { File.Delete(csv); } catch { }
                ct.ThrowIfCancellationRequested();
                throw new TimeoutException("PresentMon не завершился вовремя.");
            }
            err = await errTask;
        }
        if (!File.Exists(csv))
            throw new NoOutputException("PresentMon не записал данные. Убедитесь, что игра запущена и имя процесса указано верно (например, cs2.exe). " + err.Trim());
        try
        {
            var frameTimes = ParseCsv(csv);
            if (frameTimes.Count < 10) throw new InvalidOperationException("Слишком мало кадров — игра была свёрнута или процесс не тот.");
            return FrameStats.Compute("game", processName, frameTimes);
        }
        finally
        {
            try { File.Delete(csv); } catch { }
        }
    }

    private sealed class NoOutputException(string message) : InvalidOperationException(message);

    private static List<double> ParseCsv(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return new();
        var header = lines[0].Split(',');
        int idx = Array.FindIndex(header, h => h.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = Array.FindIndex(header, h => h.Equals("FrameTime", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = Array.FindIndex(header, h => h.Equals("MsBetweenAppStart", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) throw new InvalidOperationException("Неизвестный формат CSV PresentMon.");
        var list = new List<double>(lines.Length);
        for (int i = 1; i < lines.Length; i++)
        {
            var cols = lines[i].Split(',');
            if (cols.Length > idx && double.TryParse(cols[idx], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                list.Add(v);
        }
        return list;
    }

    private static string CapturesFile => Path.Combine(AppPaths.DataDir, "game-captures.json");

    public static List<GameCapture> LoadCaptures() => Json.Load<List<GameCapture>>(CapturesFile) ?? new();
    public static void SaveCaptures(List<GameCapture> list) => Json.Save(CapturesFile, list);
}
