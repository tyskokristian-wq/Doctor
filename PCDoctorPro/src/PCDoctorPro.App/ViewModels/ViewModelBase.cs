using CommunityToolkit.Mvvm.ComponentModel;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public abstract partial class ViewModelBase : ObservableObject, IActivatable
{
    protected readonly CompositeHardwareProvider Hardware;
    protected readonly ISensorService Sensors;
    protected readonly SettingsService Settings;
    protected readonly DialogService Dialogs;
    protected readonly NotificationService Notifications;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "";

    protected ViewModelBase(
        CompositeHardwareProvider hardware, ISensorService sensors,
        SettingsService settings, DialogService dialogs, NotificationService notifications)
    {
        Hardware = hardware; Sensors = sensors; Settings = settings;
        Dialogs = dialogs; Notifications = notifications;
    }

    public virtual void Activate() { }

    protected void RunOnUi(Action action)
    {
        if (System.Windows.Application.Current?.Dispatcher.CheckAccess() == true) action();
        else System.Windows.Application.Current?.Dispatcher.Invoke(action);
    }
}

/// <summary>Shared live machine state: snapshot is refreshed on demand, sensors stream continuously.</summary>
public sealed partial class MachineState : ObservableObject
{
    private readonly CompositeHardwareProvider _hardware;
    private readonly ISensorService _sensors;

    [ObservableProperty]
    private MachineSnapshot? _snapshot;

    [ObservableProperty]
    private bool _isDemoMode;

    [ObservableProperty]
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;

    public ISensorService Sensors => _sensors;

    public MachineState(CompositeHardwareProvider hardware, ISensorService sensors)
    {
        _hardware = hardware;
        _sensors = sensors;
    }

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var snap = await _hardware.BuildSnapshotAsync(ct);
        snap = snap with { Sensors = _sensors.Sensors.Select(s => new SensorSnapshot
        {
            Id = s.Descriptor.Id, Name = s.Descriptor.Name, Component = s.Descriptor.Component,
            ComponentName = s.Descriptor.ComponentName, Kind = s.Descriptor.Kind, Unit = s.Descriptor.Unit,
            Source = s.Descriptor.Source, Value = s.Value, Min = s.Min, Max = s.Max, Average = s.Average,
            Availability = s.Availability, TimestampUtc = s.LastUpdateUtc,
        }).ToList() };
        Snapshot = snap;
        LastRefresh = DateTimeOffset.UtcNow;
    }
}
