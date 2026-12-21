using System.Diagnostics;
using System.Globalization;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Benchmarks;

/// <summary>Запускает 3D-тест в отдельном процессе и забирает результат.</summary>
public static class GpuBenchLauncher
{
    private static Process? Running { get; set; }

    /// <summary>Завершить запущенный 3D-тест (при выходе из программы).</summary>
    public static void KillRunning()
    {
        try { Running?.Kill(true); } catch { }
    }

    public static string ModeArg(BenchDisplayMode m) => m switch
    {
        BenchDisplayMode.Windowed1080p => "1080",
        BenchDisplayMode.Windowed720p => "720",
        _ => "fullscreen",
    };

    public static async Task<GpuBenchResult> RunAsync(IEnumerable<string> scenes, double secondsPerScene, double warmup,
        BenchDisplayMode mode, CancellationToken ct)
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"pcdoctor-bench-{Guid.NewGuid():N}.json");
        var args = string.Join(" ",
            "--gpubench",
            "--out", Quote(outPath),
            "--scenes", string.Join(",", scenes),
            "--seconds", secondsPerScene.ToString(CultureInfo.InvariantCulture),
            "--warmup", warmup.ToString(CultureInfo.InvariantCulture),
            "--mode", ModeArg(mode));

        var psi = new ProcessStartInfo(AppPaths.ExePath, args) { UseShellExecute = false };
        Log.Info($"3D-тест: {args}");
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить 3D-тест");
        Running = proc;
        try { proc.PriorityClass = ProcessPriorityClass.High; } catch { }

        try
        {
            await proc.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(true); } catch { }
            throw;
        }
        finally
        {
            Running = null;
        }

        var result = Json.Load<GpuBenchResult>(outPath) ?? new GpuBenchResult
        {
            Success = false,
            Error = $"3D-тест завершился без результата (код {proc.ExitCode}). Проверьте, что установлен драйвер видеокарты с поддержкой OpenGL 3.3.",
        };
        try { File.Delete(outPath); } catch { }
        if (!result.Success && result.Aborted) result.Error ??= "Тест прерван клавишей Esc";
        return result;
    }

    private static string Quote(string s) => "\"" + s + "\"";
}
