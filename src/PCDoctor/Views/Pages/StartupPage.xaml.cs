using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PCDoctor.Core.Optimization;

namespace PCDoctor.Views.Pages;

public partial class StartupPage : Page
{
    private List<StartupItem> _items = new();

    public StartupPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Reload();
    }

    private void Reload()
    {
        _items = StartupManager.List();
        List.ItemsSource = null;
        List.ItemsSource = _items;
        StatusText.Text = $"Элементов: {_items.Count}, включено: {_items.Count(i => i.Enabled)}";
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: StartupItem item } toggle)
        {
            try
            {
                StartupManager.SetEnabled(item, toggle.IsChecked == true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "PC Doctor", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            StatusText.Text = $"Элементов: {_items.Count}, включено: {_items.Count(i => i.Enabled)}";
        }
    }

    private void OnDisableKnown(object sender, RoutedEventArgs e)
    {
        var targets = _items.Where(i => i.Enabled && StartupManager.IsSafeToDisable(i)).ToList();
        if (targets.Count == 0)
        {
            StatusText.Text = "Нечего отключать — известные лаунчеры и мессенджеры уже не запускаются автоматически.";
            return;
        }
        var names = string.Join("\n• ", targets.Select(t => t.Name));
        if (MessageBox.Show($"Отключить автозапуск:\n• {names}\n\nПрограммы останутся установленными, их можно запускать вручную.",
                "Автозагрузка", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var t in targets)
        {
            try { StartupManager.SetEnabled(t, false); } catch { /* ignore */ }
        }
        Reload();
    }
}
