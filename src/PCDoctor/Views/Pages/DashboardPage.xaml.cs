using System.Windows;
using System.Windows.Controls;
using PCDoctor.ViewModels;

namespace PCDoctor.Views.Pages;

public partial class DashboardPage : Page
{
    public DashboardPage()
    {
        InitializeComponent();
        DataContext = DashboardViewModel.Instance;
    }

    private void OnOpenPrediction(object sender, RoutedEventArgs e) => MainWindow.Instance?.Navigate(typeof(PredictionPage));

    private void OnStartWizard(object sender, RoutedEventArgs e) => MainWindow.Instance?.Navigate(typeof(WizardPage));
}
