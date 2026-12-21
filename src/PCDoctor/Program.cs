using System.Windows;
using PCDoctor.Core.Services;
using PCDoctor.Gpu;

namespace PCDoctor;

public static class Program
{
    public static bool ResumeRequested { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Режим 3D-теста: тот же exe, без WPF
        if (args.Contains("--gpubench"))
            return GpuBenchApp.Run(args);

        // Самопроверка (используется в CI на Windows): ничего не меняет в системе
        if (args.Contains("--selftest"))
            return Core.SelfTest.Run(args);

        ResumeRequested = args.Contains("--resume");

        // Только один экземпляр интерфейса
        using var mutex = new Mutex(true, "PCDoctor.SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show("PC Doctor уже запущен.", "PC Doctor", MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Необработанное исключение", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Необработанное исключение задачи", e.Exception);
            e.SetObserved();
        };

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
