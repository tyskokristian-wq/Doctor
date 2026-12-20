using System.ComponentModel;
using System.Windows;
using PCDoctorPro.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        try
        {
            var settings = App.ServiceProvider?.GetService(typeof(SettingsService)) as SettingsService;
            var testRunning = (DataContext as MainViewModel)?.Navigation.Current is TestingViewModel t && t.IsRunning;
            if (testRunning)
            {
                var res = MessageBox.Show(this, "A test is running. Stop it and exit?",
                    "PC Doctor Pro", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (res != MessageBoxResult.Yes) { e.Cancel = true; return; }
            }
            // Worker processes are killed via Job Object + Dispose on exit (see App.OnExit).
            if (settings?.Current.CloseBehavior == "Minimize")
            {
                e.Cancel = true;
                Hide();
            }
        }
        catch { /* Best-effort cleanup path: must never throw. */ }
    }
}
