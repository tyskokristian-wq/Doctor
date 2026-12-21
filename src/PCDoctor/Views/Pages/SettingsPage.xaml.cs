using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PCDoctor.Core.Benchmarks;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Services;

namespace PCDoctor.Views.Pages;

public partial class SettingsPage : Page
{
    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var s = AppSettings.Current;
        ThemeBox.SelectedIndex = s.Theme switch { "Dark" => 1, "Light" => 2, _ => 0 };
        PresetBox.SelectedIndex = (int)s.Preset;
        PresentMonPath.Text = PresentMonCapture.FindExe() ?? "не найден — будет скачан автоматически";
        var hw = HardwareMonitor.Instance;
        SensorStatus.Text = hw.CpuTempAvailable ? "температура CPU читается" :
                            PawnIoInstaller.IsInstalled() ? "PawnIO установлен, но датчик не найден" : "температура CPU недоступна — установите PawnIO";
        _loading = false;
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string theme }) return;
        AppSettings.Current.Theme = theme;
        AppSettings.Current.Save();
        App.ApplyTheme(theme);
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ViewModels.WizardViewModel.Instance.PresetIndex = PresetBox.SelectedIndex;
    }

    private void OnPickPresentMon(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PresentMon (*.exe)|*.exe", Title = "Укажите консольный PresentMon" };
        if (dlg.ShowDialog() != true) return;
        AppSettings.Current.PresentMonPath = dlg.FileName;
        AppSettings.Current.Save();
        PresentMonPath.Text = dlg.FileName;
    }

    private void OnOpenData(object sender, RoutedEventArgs e) => Shell.OpenUrl(AppPaths.DataDir);
    private void OnOpenLog(object sender, RoutedEventArgs e) => Shell.OpenUrl(AppPaths.LogFile);
    private void OnOpenPawnIo(object sender, RoutedEventArgs e) => Shell.OpenUrl(PawnIoInstaller.Site);

    private async void OnInstallPawnIo(object sender, RoutedEventArgs e)
    {
        var ok = await PawnIoInstaller.DownloadAndRunAsync(new Progress<string>(m => SensorStatus.Text = m));
        if (ok) SensorStatus.Text = "PawnIO установлен — перезапустите PC Doctor";
    }
}
