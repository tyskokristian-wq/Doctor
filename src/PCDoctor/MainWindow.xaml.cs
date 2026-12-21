using System.Windows;
using PCDoctor.Views.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace PCDoctor;

public partial class MainWindow : FluentWindow
{
    public static MainWindow? Instance { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        // Mica есть только в Windows 11; в Windows 10 — обычный сплошной фон
        if (Environment.OSVersion.Version.Build < 22000)
        {
            WindowBackdropType = WindowBackdropType.None;
            SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        }
        if (Core.Services.AppSettings.Current.Theme == "System")
            SystemThemeWatcher.Watch(this);
        Closing += (_, e) =>
        {
            if (!Core.TestRunner.IsBusy) return;
            var r = System.Windows.MessageBox.Show("Сейчас идёт тест. Прервать его и закрыть PC Doctor?", "PC Doctor",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
            if (r != System.Windows.MessageBoxResult.Yes) e.Cancel = true;
        };
        Loaded += (_, _) =>
        {
            // После перезагрузки мастер продолжает с повторного теста
            if (Program.ResumeRequested) Navigate(typeof(WizardPage));
            else Navigate(typeof(DashboardPage));
        };
    }

    public void Navigate(Type page) => RootNavigation.Navigate(page);
}
