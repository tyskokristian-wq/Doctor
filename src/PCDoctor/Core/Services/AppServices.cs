using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCDoctor.Core.Services;

public static class AppPaths
{
    public static string DataDir { get; } = Ensure(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCDoctor"));

    public static string SessionsDir { get; } = Ensure(Path.Combine(DataDir, "sessions"));
    public static string ReportsDir { get; } = Ensure(Path.Combine(DataDir, "reports"));
    public static string ToolsDir { get; } = Ensure(Path.Combine(DataDir, "tools"));
    public static string LogFile => Path.Combine(DataDir, "pcdoctor.log");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string BackupFile => Path.Combine(DataDir, "tweaks-backup.json");
    public static string CurrentSessionFile => Path.Combine(DataDir, "current-session.json");

    public static string ExePath => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;

    private static string Ensure(string dir)
    {
        try { Directory.CreateDirectory(dir); } catch { /* ignore */ }
        return dir;
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    public static T? Load<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
        }
        catch (Exception ex)
        {
            Log.Error($"Не удалось прочитать {path}", ex);
            return null;
        }
    }

    public static void Save<T>(string path, T value)
    {
        try
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, true);
        }
        catch (Exception ex)
        {
            Log.Error($"Не удалось сохранить {path}", ex);
        }
    }
}

public static class Log
{
    private static readonly object Sync = new();

    public static event Action<string>? MessageLogged;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex == null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss} [{level}] {message}";
        lock (Sync)
        {
            try
            {
                var fi = new FileInfo(AppPaths.LogFile);
                if (fi.Exists && fi.Length > 5 * 1024 * 1024) fi.Delete();
                File.AppendAllText(AppPaths.LogFile, line + Environment.NewLine);
            }
            catch { /* ignore */ }
        }
        Debug.WriteLine(line);
        MessageLogged?.Invoke(line);
    }
}

public enum TestPreset { Quick, Standard, Thorough }

public enum BenchDisplayMode { FullscreenNative, Windowed1080p, Windowed720p }

public sealed class AppSettings
{
    public TestPreset Preset { get; set; } = TestPreset.Standard;
    public BenchDisplayMode BenchDisplay { get; set; } = BenchDisplayMode.FullscreenNative;
    public string Theme { get; set; } = "System";
    public bool CreateRestorePoint { get; set; } = true;
    public string? PresentMonPath { get; set; }
    public string? LastGameProcess { get; set; }

    private static AppSettings? _current;

    public static AppSettings Current => _current ??= Json.Load<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings();

    public void Save() => Json.Save(AppPaths.SettingsFile, this);

    // Длительности тестов (сек) по пресету
    public int SceneSeconds => Preset switch { TestPreset.Quick => 15, TestPreset.Thorough => 45, _ => 25 };
    public int CpuStressSeconds => Preset switch { TestPreset.Quick => 60, TestPreset.Thorough => 300, _ => 150 };
    public int GpuStressSeconds => Preset switch { TestPreset.Quick => 60, TestPreset.Thorough => 300, _ => 150 };
    public int CpuBenchSeconds => Preset switch { TestPreset.Quick => 5, TestPreset.Thorough => 15, _ => 8 };
    public int DiskTestMb => Preset switch { TestPreset.Quick => 512, TestPreset.Thorough => 2048, _ => 1024 };
}

public static class Shell
{
    public sealed record Result(int ExitCode, string Output, string Error);

    /// <summary>Запуск консольной утилиты без окна, с ожиданием и таймаутом.</summary>
    /// <summary>Кодировка консоли (на русской Windows — CP866), иначе вывод powercfg/schtasks превращается в «кракозябры».</summary>
    private static readonly System.Text.Encoding OemEncoding = GetOem();

    private static System.Text.Encoding GetOem()
    {
        try
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            return System.Text.Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch { return System.Text.Encoding.UTF8; }
    }

    public static Result Run(string file, string args, int timeoutMs = 60_000, bool utf8 = false)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = utf8 ? System.Text.Encoding.UTF8 : OemEncoding,
                StandardErrorEncoding = utf8 ? System.Text.Encoding.UTF8 : OemEncoding,
            };
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                return new Result(-1, outTask.IsCompleted ? outTask.Result : "", "timeout");
            }
            p.WaitForExit();
            return new Result(p.ExitCode, outTask.Result, errTask.Result);
        }
        catch (Exception ex)
        {
            return new Result(-1, "", ex.Message);
        }
    }

    public static Task<Result> RunAsync(string file, string args, int timeoutMs = 60_000) =>
        Task.Run(() => Run(file, args, timeoutMs));

    public static string System32(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Не удалось открыть ссылку", ex); }
    }
}
