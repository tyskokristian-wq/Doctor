using System.Windows;
using System.Windows.Controls;
using PCDoctor.ViewModels;

namespace PCDoctor.Views.Pages;

public partial class WizardPage : Page
{
    public WizardPage()
    {
        InitializeComponent();
        DataContext = WizardViewModel.Instance;
    }

    private void OnOpenResults(object sender, RoutedEventArgs e) => MainWindow.Instance?.Navigate(typeof(ResultsPage));
}
