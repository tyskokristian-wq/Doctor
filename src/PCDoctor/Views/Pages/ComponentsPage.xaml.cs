using System.Windows.Controls;
using PCDoctor.ViewModels;

namespace PCDoctor.Views.Pages;

public partial class ComponentsPage : Page
{
    public ComponentsPage()
    {
        InitializeComponent();
        DataContext = ComponentsViewModel.Instance;
    }
}
