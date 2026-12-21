using System.Windows.Controls;
using PCDoctor.ViewModels;

namespace PCDoctor.Views.Pages;

public partial class PredictionPage : Page
{
    public PredictionPage()
    {
        InitializeComponent();
        DataContext = PredictionViewModel.Instance;
    }
}
