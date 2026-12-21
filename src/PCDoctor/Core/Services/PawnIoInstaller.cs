using System.Diagnostics;
using System.Text.Json;

namespace PCDoctor.Core.Services;

/// <summary>
/// PawnIO — подписанный драйвер, через который LibreHardwareMonitor читает датчики процессора
/// (замена устаревшему WinRing0). Без него температура CPU недоступна.
/// </summary>
public static class PawnIoInstaller
{
    public const string Site = "https://pawnio.eu/";

    public static bool IsInstalled()
    {
        try { return LibreHardwareMonitor.PawnIo.PawnIo.IsInstalled; }
        catch { return false; }
    }

    /// <summary>Скачивает официальный установщик с GitHub (namazso/PawnIO.Setup) и запускает его.</summary>
    public static async Task<bool> DownloadAndRunAsync(IProgress<string>? progress, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PCDoctor/1.0");
            progress?.Report("Ищу установщик PawnIO…");
            var json = await http.GetStringAsync("https://api.github.com/repos/namazso/PawnIO.Setup/releases/latest", ct);
            using var doc = JsonDocument.Parse(json);
            string? url = null, name = null;
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var n = a.GetProperty("name").GetString() ?? "";
                if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    url = a.GetProperty("browser_download_url").GetString();
                    name = n;
                    break;
                }
            }
            if (url == null) throw new InvalidOperationException("установщик не найден в релизе");
            progress?.Report("Скачиваю PawnIO…");
            var path = Path.Combine(AppPaths.ToolsDir, name!);
            await File.WriteAllBytesAsync(path, await http.GetByteArrayAsync(url, ct), ct);
            progress?.Report("Запускаю установщик PawnIO — следуйте его указаниям, затем перезапустите PC Doctor.");
            using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            if (p != null) await p.WaitForExitAsync(ct);
            return IsInstalled();
        }
        catch (Exception ex)
        {
            Log.Warn("Автоустановка PawnIO не удалась: " + ex.Message);
            progress?.Report("Не удалось скачать автоматически — открываю сайт pawnio.eu");
            Shell.OpenUrl(Site);
            return false;
        }
    }
}
