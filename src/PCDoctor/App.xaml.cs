using System.Windows;
using System.Windows.Threading;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Services;
using Wpf.Ui.Appearance;

namespace PCDoctor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherException;
        ApplyTheme(AppSettings.Current.Theme);
        HardwareMonitor.Instance.Start();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    public static void ApplyTheme(string theme)
    {
        var t = theme switch
        {
            "Light" => ApplicationTheme.Light,
            "Dark" => ApplicationTheme.Dark,
            _ => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light ? ApplicationTheme.Light : ApplicationTheme.Dark,
        };
        var backdrop = Environment.OSVersion.Version.Build >= 22000 ? Wpf.Ui.Controls.WindowBackdropType.Mica : Wpf.Ui.Controls.WindowBackdropType.None;
        ApplicationThemeManager.Apply(t, backdrop, true);
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Ошибка интерфейса", e.Exception);
        MessageBox.Show($"Произошла ошибка:\n{e.Exception.Message}\n\nПодробности в журнале:\n{AppPaths.LogFile}",
            "PC Doctor", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Core.Benchmarks.GpuBenchLauncher.KillRunning();
        HardwareMonitor.Instance.Dispose();
        base.OnExit(e);
    }
}
