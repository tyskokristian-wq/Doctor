using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PCDoctorPro.App.Services;
using PCDoctorPro.App.ViewModels;
using PCDoctorPro.Core.Diagnostics;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Scoring;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Hardware.Sensors;
using PCDoctorPro.Infrastructure.Configuration;
using PCDoctorPro.Infrastructure.Database;
using PCDoctorPro.Infrastructure.Logging;
using PCDoctorPro.Infrastructure.Storage;
using PCDoctorPro.Reports;

namespace PCDoctorPro.App;

public partial class App : System.Windows.Application
{
    public static IServiceProvider? ServiceProvider { get; private set; }

    private ServiceProvider? _services;
    private TrayIconManager? _tray;
    private ILogger<App>? _log;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            try
            {
                _log?.LogCritical((Exception?)args.ExceptionObject, "Unhandled exception");
                MessageBox.Show("A fatal error occurred. See logs in %AppData%\\PCDoctorPro\\logs.",
                    "PC Doctor Pro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { /* Best-effort cleanup path: must never throw. */ }
        };
        DispatcherUnhandledException += (_, args) =>
        {
            _log?.LogError(args.Exception, "UI thread exception");
            MessageBox.Show($"An error occurred:\n{args.Exception.Message}", "PC Doctor Pro",
                MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            b.ClearProviders();
            b.AddConsole();
            b.AddRollingFile();
            b.SetMinimumLevel(LogLevel.Information);
        });

        var demoMode = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);

        services.AddSingleton<SettingsService>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<LocalizationService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<MonitoringStore>();
        services.AddSingleton<TestOrchestrator>();
        services.AddSingleton<WorkerClient>();
        services.AddSingleton<MachineState>();
        services.AddSingleton<IScoringService, ScoringEngine>();
        services.AddSingleton<IRecommendationEngine, RecommendationEngine>();
        services.AddSingleton<IReportService, ReportService>();
        services.AddSingleton<IDiagnosticSessionStore, SqliteSessionStore>();
        services.AddSingleton<IReferenceDatabase>(sp =>
            new SqliteReferenceDatabase(sp.GetRequiredService<ILogger<SqliteReferenceDatabase>>(), AppPaths.DatabasePath));

        if (demoMode)
        {
            services.AddSingleton<MockHardwareProvider>();
            services.AddSingleton<IHardwareProvider>(sp => sp.GetRequiredService<MockHardwareProvider>());
            services.AddSingleton<ISensorService, MockSensorService>();
        }
        else
        {
            services.AddSingleton<IHardwareProvider, WmiHardwareProvider>();
            services.AddSingleton<ISensorService, LibreSensorService>();
        }
        services.AddSingleton<CompositeHardwareProvider>();

        // ViewModels
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<MonitoringViewModel>();
        services.AddSingleton<CpuViewModel>();
        services.AddSingleton<GpuViewModel>();
        services.AddSingleton<MemoryViewModel>();
        services.AddSingleton<StorageViewModel>();
        services.AddSingleton<MotherboardViewModel>();
        services.AddSingleton<CoolingViewModel>();
        services.AddSingleton<PowerViewModel>();
        services.AddSingleton<BatteryViewModel>();
        services.AddSingleton<SystemViewModel>();
        services.AddSingleton<TestingViewModel>();
        services.AddSingleton<StressViewModel>();
        services.AddSingleton<ResultsViewModel>();
        services.AddSingleton<RecommendationsViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<ComparisonViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<AboutViewModel>();
        services.AddSingleton<MainWindow>();

        _services = services.BuildServiceProvider();
        ServiceProvider = _services;
        _log = _services.GetRequiredService<ILogger<App>>();

        var settings = _services.GetRequiredService<SettingsService>();
        settings.Load();
        _services.GetRequiredService<LocalizationService>().Apply(settings.Current.Language);

        var machine = _services.GetRequiredService<MachineState>();
        if (demoMode)
        {
            // ObservableObject property set via reflection-free internal: recreate flag through field.
            typeof(MachineState).GetProperty("IsDemoMode")?.SetValue(machine, true);
        }

        // Cleanup orphaned benchmark temp files from crashed runs.
        try
        {
            var removed = Benchmarks.Storage.StorageBenchmark.CleanupOrphanedTempFiles(
                Path.GetTempPath(), AppPaths.TempDirectory);
            if (removed > 0) _log.LogInformation("Removed {Count} orphaned benchmark temp files", removed);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Temp cleanup failed"); }

        // Start sensors.
        var sensors = _services.GetRequiredService<ISensorService>();
        sensors.PollInterval = TimeSpan.FromMilliseconds(settings.Current.SensorPollMs);
        try { await sensors.StartAsync(); }
        catch (Exception ex) { _log.LogError(ex, "Sensor service failed to start"); }

        _tray = new TrayIconManager(_services.GetRequiredService<ILogger<TrayIconManager>>());
        _tray.Show();

        // Initial hardware snapshot (async, non-blocking).
        _ = Task.Run(async () =>
        {
            try { await machine.RefreshAsync(); }
            catch (Exception ex) { _log.LogError(ex, "Initial hardware snapshot failed"); }
        });

        var main = _services.GetRequiredService<MainWindow>();
        MainWindow = main;
        main.DataContext = _services.GetRequiredService<MainViewModel>();
        _services.GetRequiredService<NavigationService>().Navigate(PageKey.Dashboard);
        main.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            // Ensure worker processes cannot outlive the app.
            _services?.GetService<WorkerClient>()?.Dispose();
            _services?.GetService<ISensorService>()?.Dispose();
            _tray?.Dispose();
            _services?.Dispose();
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
        base.OnExit(e);
    }
}

/// <summary>Demo-mode sensor service backed by MockHardwareProvider scenarios.</summary>
public sealed class MockSensorService : ISensorService
{
    private readonly MockHardwareProvider _mock;
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private List<Core.Models.SensorReading> _sensors = new();
    private bool _disposed;

    public event EventHandler<SensorUpdatedEventArgs>? SensorsUpdated;
    public IReadOnlyList<Core.Models.SensorReading> Sensors => _sensors;
    public bool IsRunning => _loop is { IsCompleted: false };
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public MockSensorService(MockHardwareProvider mock) => _mock = mock;

    public Task StartAsync(CancellationToken ct = default)
    {
        _sensors = _mock.BuildMockSensors().ToList();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _loop = Task.Run(LoopAsync);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_cts is not null) await _cts.CancelAsync();
        _timer?.Dispose();
        _timer = null;
    }

    public Task RefreshOnceAsync(CancellationToken ct = default)
    {
        var rnd = new Random();
        foreach (var s in _sensors)
        {
            if (s.Value.HasValue)
                s.Update(s.Value.Value + (rnd.NextDouble() - 0.5) * 2, Core.Enums.DataAvailability.Available);
        }
        SensorsUpdated?.Invoke(this, new SensorUpdatedEventArgs { UpdatedCount = _sensors.Count });
        return Task.CompletedTask;
    }

    private async Task LoopAsync()
    {
        _timer = new PeriodicTimer(PollInterval);
        try
        {
            while (_cts is not null && await _timer.WaitForNextTickAsync(_cts.Token))
                await RefreshOnceAsync(_cts.Token);
        }
        catch (OperationCanceledException) { /* Expected on cancellation. */ }
    }

    public Core.Models.SensorReading? Find(string sensorId)
        => _sensors.FirstOrDefault(s => s.Descriptor.Id == sensorId);

    public IReadOnlyList<Core.Models.SensorReading> FindByKind(Core.Enums.SensorKind kind, Core.Enums.ComponentType? component = null)
        => _sensors.Where(s => s.Descriptor.Kind == kind && (component == null || s.Descriptor.Component == component)).ToList();

    public void ResetMinMax()
    {
        foreach (var s in _sensors) s.ResetStatistics();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* Best-effort cleanup path: must never throw. */ }
        _cts?.Dispose();
    }
}
