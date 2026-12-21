using System.Management;
using Microsoft.Win32;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Optimization;

public static class RestorePoint
{
    /// <summary>Создаёт точку восстановления Windows. Возвращает null при успехе или текст ошибки.</summary>
    public static Task<string?> CreateAsync(string description) => Task.Run<string?>(() =>
    {
        const string freqPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
        object? oldFreq = Reg.Get(RegistryHive.LocalMachine, freqPath, "SystemRestorePointCreationFrequency");
        try
        {
            // Снимаем ограничение Windows «одна точка в сутки»
            using (var b = Reg.Base(RegistryHive.LocalMachine))
            using (var k = b.CreateSubKey(freqPath, true))
                k.SetValue("SystemRestorePointCreationFrequency", 0, RegistryValueKind.DWord);

            // Включаем защиту системного диска, если она выключена
            var drive = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";
            Shell.Run("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"Enable-ComputerRestore -Drive '{drive}'\"", 60000);

            using var cls = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null);
            var inParams = cls.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = description;
            inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
            inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
            var outParams = cls.InvokeMethod("CreateRestorePoint", inParams, null);
            var code = Convert.ToInt32(outParams?["ReturnValue"] ?? -1);
            return code == 0 ? null : $"код ошибки {code} (возможно, защита системы отключена)";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        finally
        {
            try
            {
                using var b = Reg.Base(RegistryHive.LocalMachine);
                using var k = b.CreateSubKey(freqPath, true);
                if (oldFreq == null) k.DeleteValue("SystemRestorePointCreationFrequency", false);
                else k.SetValue("SystemRestorePointCreationFrequency", oldFreq, RegistryValueKind.DWord);
            }
            catch { /* ignore */ }
        }
    });

    public static void OpenSystemRestore()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Shell.System32("rstrui.exe")) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Не удалось открыть восстановление системы", ex); }
    }
}

/// <summary>Продолжение мастера после перезагрузки (через планировщик — с правами администратора без UAC).</summary>
public static class ResumeTask
{
    private const string TaskName = "PCDoctor_Resume";

    public static bool Register()
    {
        var exe = AppPaths.ExePath;
        var r = Shell.Run(Shell.System32("schtasks.exe"),
            $"/Create /TN {TaskName} /TR \"\\\"{exe}\\\" --resume\" /SC ONLOGON /RL HIGHEST /F /IT /DELAY 0000:20", 20000);
        if (r.ExitCode != 0) Log.Warn("Не удалось создать задачу продолжения: " + r.Error + r.Output);
        return r.ExitCode == 0;
    }

    public static void Remove() => Shell.Run(Shell.System32("schtasks.exe"), $"/Delete /TN {TaskName} /F", 15000);

    public static void Reboot() => Shell.Run(Shell.System32("shutdown.exe"), "/r /t 5 /c \"PC Doctor: перезагрузка для применения оптимизаций\"", 10000);
}

public sealed class StartupItem
{
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public string Location { get; set; } = "";
    public bool Enabled { get; set; }
    internal RegistryHive Hive { get; set; }
    internal string ApprovedPath { get; set; } = "";
    internal string ApprovedName { get; set; } = "";
    public string Publisher => Command.Contains("\\Program Files", StringComparison.OrdinalIgnoreCase) ? "Программа" : "";
}

/// <summary>
/// Автозагрузка — тем же механизмом, что и Диспетчер задач (ключи StartupApproved),
/// поэтому всё отключённое видно и включается обратно в Диспетчере задач.
/// </summary>
public static class StartupManager
{
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupItem> List()
    {
        var items = new List<StartupItem>();
        AddRun(items, RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Run", "Реестр (пользователь)");
        AddRun(items, RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Run", "Реестр (все пользователи)");
        AddRun(items, RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32", "Реестр (32-бит)");
        AddFolder(items, RegistryHive.CurrentUser, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Папка автозагрузки");
        AddFolder(items, RegistryHive.LocalMachine, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Папка автозагрузки (общая)");
        return items.OrderBy(i => i.Name).ToList();
    }

    private static void AddRun(List<StartupItem> items, RegistryHive hive, string path, string approvedKey, string location)
    {
        try
        {
            using var b = Reg.Base(hive);
            using var k = b.OpenSubKey(path);
            if (k == null) return;
            foreach (var name in k.GetValueNames().Where(n => !string.IsNullOrEmpty(n)))
            {
                items.Add(new StartupItem
                {
                    Name = name,
                    Command = k.GetValue(name)?.ToString() ?? "",
                    Location = location,
                    Hive = hive,
                    ApprovedPath = Approved + approvedKey,
                    ApprovedName = name,
                    Enabled = IsEnabled(hive, Approved + approvedKey, name),
                });
            }
        }
        catch { /* ignore */ }
    }

    private static void AddFolder(List<StartupItem> items, RegistryHive hive, string folder, string location)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.EnumerateFiles(folder).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
            {
                var file = Path.GetFileName(f);
                items.Add(new StartupItem
                {
                    Name = Path.GetFileNameWithoutExtension(f),
                    Command = f,
                    Location = location,
                    Hive = hive,
                    ApprovedPath = Approved + "StartupFolder",
                    ApprovedName = file,
                    Enabled = IsEnabled(hive, Approved + "StartupFolder", file),
                });
            }
        }
        catch { /* ignore */ }
    }

    private static bool IsEnabled(RegistryHive hive, string path, string name)
    {
        // Первый байт: 02/06 — включено, 03/07 — отключено
        return Reg.Get(hive, path, name) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
    }

    public static void SetEnabled(StartupItem item, bool enabled)
    {
        using var b = Reg.Base(item.Hive);
        using var k = b.CreateSubKey(item.ApprovedPath, true);
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
        {
            var ft = BitConverter.GetBytes(DateTime.Now.ToFileTimeUtc());
            Array.Copy(ft, 0, data, 4, 8);
        }
        k.SetValue(item.ApprovedName, data, RegistryValueKind.Binary);
        item.Enabled = enabled;
    }

    /// <summary>Известные «тяжёлые» элементы автозагрузки, которые обычно можно отключить.</summary>
    public static bool IsSafeToDisable(StartupItem i)
    {
        string[] patterns = { "Steam", "EpicGames", "Discord", "Spotify", "Teams", "Skype", "OneDrive", "Yandex", "Opera", "Edge", "uTorrent",
                              "qBittorrent", "Origin", "EADM", "Ubisoft", "Battle.net", "GoogleUpdate", "CCleaner", "Viber", "Telegram", "Zoom", "AdobeGC", "Adobe" };
        string s = i.Name + " " + i.Command;
        return patterns.Any(p => s.Contains(p, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class TweakResult
{
    public Tweak Tweak { get; init; } = null!;
    public bool Success { get; init; }
    public string Message { get; init; } = "";
}

public static class OptimizationEngine
{
    public static async Task<List<TweakResult>> ApplyAsync(IEnumerable<Tweak> tweaks, bool restorePoint, IProgress<string>? progress, CancellationToken ct = default)
    {
        var results = new List<TweakResult>();
        var list = tweaks.ToList();
        if (restorePoint)
        {
            progress?.Report("Создаю точку восстановления Windows…");
            var err = await RestorePoint.CreateAsync("PC Doctor: перед оптимизацией");
            progress?.Report(err == null ? "✔ Точка восстановления создана" : $"⚠ Точку восстановления создать не удалось: {err}. Продолжаю — все изменения можно откатить в программе.");
        }

        var backup = TweakBackup.Instance;
        foreach (var t in list)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Применяю: {t.Title}…");
            try
            {
                var msg = await Task.Run(() => t.Apply(backup), ct);
                if (!t.IsAction) backup.MarkApplied(t.Id);
                results.Add(new TweakResult { Tweak = t, Success = true, Message = msg });
                progress?.Report($"✔ {t.Title}: {msg}");
                Log.Info($"Твик {t.Id} применён: {msg}");
            }
            catch (Exception ex)
            {
                results.Add(new TweakResult { Tweak = t, Success = false, Message = ex.Message });
                progress?.Report($"✖ {t.Title}: {ex.Message}");
                Log.Error($"Твик {t.Id}", ex);
            }
        }
        SystemInfo.Refresh();
        return results;
    }

    public static async Task<int> RevertAllAsync(IProgress<string>? progress)
    {
        var backup = TweakBackup.Instance;
        int n = 0;
        foreach (var t in TweakCatalog.All.Where(t => t.Revertible && backup.Has(t.Id)).ToList())
        {
            progress?.Report($"Откат: {t.Title}…");
            try
            {
                await Task.Run(() => t.Revert(backup));
                backup.Clear(t.Id);
                n++;
            }
            catch (Exception ex)
            {
                progress?.Report($"✖ {t.Title}: {ex.Message}");
                Log.Error($"Откат {t.Id}", ex);
            }
        }
        SystemInfo.Refresh();
        return n;
    }

    public static async Task RevertAsync(Tweak t)
    {
        var backup = TweakBackup.Instance;
        await Task.Run(() => t.Revert(backup));
        backup.Clear(t.Id);
    }
}
