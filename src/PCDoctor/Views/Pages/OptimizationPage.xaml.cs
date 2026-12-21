using System.Windows.Controls;
using PCDoctor.ViewModels;

namespace PCDoctor.Views.Pages;

public partial class OptimizationPage : Page
{
    public OptimizationPage()
    {
        InitializeComponent();
        DataContext = OptimizationViewModel.Instance;
        Loaded += async (_, _) => { if (!OptimizationViewModel.Instance.IsBusy) await OptimizationViewModel.Instance.RefreshAsync(); };
    }
}
