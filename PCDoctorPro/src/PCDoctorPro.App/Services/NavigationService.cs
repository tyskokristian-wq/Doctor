using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace PCDoctorPro.App.Services;

public enum PageKey
{
    Dashboard, Monitoring, Cpu, Gpu, Memory, Storage, Motherboard, Cooling,
    Power, Battery, System, Testing, Stress, Results, Recommendations,
    History, Comparison, Reports, Settings, About
}

public sealed class NavigationService : ObservableObject
{
    private readonly IServiceProvider _services;
    private ObservableObject? _current;
    private PageKey _currentKey = PageKey.Dashboard;

    public NavigationService(IServiceProvider services) => _services = services;

    public ObservableObject? Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    public PageKey CurrentKey
    {
        get => _currentKey;
        private set => SetProperty(ref _currentKey, value);
    }

    public void Navigate(PageKey key)
    {
        var vm = key switch
        {
            PageKey.Dashboard => Get<ViewModels.DashboardViewModel>(),
            PageKey.Monitoring => Get<ViewModels.MonitoringViewModel>(),
            PageKey.Cpu => Get<ViewModels.CpuViewModel>(),
            PageKey.Gpu => Get<ViewModels.GpuViewModel>(),
            PageKey.Memory => Get<ViewModels.MemoryViewModel>(),
            PageKey.Storage => Get<ViewModels.StorageViewModel>(),
            PageKey.Motherboard => Get<ViewModels.MotherboardViewModel>(),
            PageKey.Cooling => Get<ViewModels.CoolingViewModel>(),
            PageKey.Power => Get<ViewModels.PowerViewModel>(),
            PageKey.Battery => Get<ViewModels.BatteryViewModel>(),
            PageKey.System => Get<ViewModels.SystemViewModel>(),
            PageKey.Testing => Get<ViewModels.TestingViewModel>(),
            PageKey.Stress => Get<ViewModels.StressViewModel>(),
            PageKey.Results => Get<ViewModels.ResultsViewModel>(),
            PageKey.Recommendations => Get<ViewModels.RecommendationsViewModel>(),
            PageKey.History => Get<ViewModels.HistoryViewModel>(),
            PageKey.Comparison => Get<ViewModels.ComparisonViewModel>(),
            PageKey.Reports => Get<ViewModels.ReportsViewModel>(),
            PageKey.Settings => Get<ViewModels.SettingsViewModel>(),
            PageKey.About => Get<ViewModels.AboutViewModel>(),
            _ => Get<ViewModels.DashboardViewModel>(),
        };
        CurrentKey = key;
        Current = vm;
        if (vm is IActivatable a) a.Activate();
    }

    private T Get<T>() where T : ObservableObject => _services.GetRequiredService<T>();
}

public interface IActivatable
{
    void Activate();
}
