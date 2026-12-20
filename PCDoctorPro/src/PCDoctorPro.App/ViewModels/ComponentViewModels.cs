using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCDoctorPro.App.Services;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Hardware.Providers;
using PCDoctorPro.Infrastructure.Configuration;

namespace PCDoctorPro.App.ViewModels;

public sealed partial class InfoItem : ObservableObject
{
    [ObservableProperty] private string _caption = "";
    [ObservableProperty] private string _value = "—";
}

public abstract partial class ComponentViewModelBase : ViewModelBase
{
    protected readonly MachineState Machine;

    protected ComponentViewModelBase(
        CompositeHardwareProvider hardware, ISensorService sensors, SettingsService settings,
        DialogService dialogs, NotificationService notifications, MachineState machine)
        : base(hardware, sensors, settings, dialogs, notifications)
    {
        Machine = machine;
        InfoItems = new ObservableCollection<InfoItem>();
        Sensors.SensorsUpdated += (_, _) => RefreshLive();
    }

    public ObservableCollection<InfoItem> InfoItems { get; }

    [ObservableProperty] private ObservableCollection<SensorRow> _liveSensors = new();
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _subtitle = "";

    protected abstract ComponentType Component { get; }
    protected abstract void BuildInfo(MachineSnapshot snap);

    public override async void Activate() => await RefreshAsync();

    [RelayCommand]
    protected async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (Machine.Snapshot is null) await Machine.RefreshAsync();
            var snap = Machine.Snapshot;
            if (snap is not null) RunOnUi(() =>
            {
                InfoItems.Clear();
                BuildInfo(snap);
            });
            RefreshLive();
        }
        catch (Exception ex) { StatusMessage = ex.Message; }
        finally { IsBusy = false; }
    }

    protected void RefreshLive()
    {
        var rows = Sensors.FindByKind(SensorKind.Temperature, Component)
            .Concat(Sensors.FindByKind(SensorKind.Load, Component))
            .Concat(Sensors.FindByKind(SensorKind.Clock, Component))
            .Concat(Sensors.FindByKind(SensorKind.Power, Component))
            .Concat(Sensors.FindByKind(SensorKind.Voltage, Component))
            .Concat(Sensors.FindByKind(SensorKind.FanSpeed, Component))
            .Concat(Sensors.FindByKind(SensorKind.FanControl, Component))
            .Select(s => new SensorRow(s)).ToList();
        RunOnUi(() => LiveSensors = new ObservableCollection<SensorRow>(rows));
    }

    protected void Add(string caption, string? value)
        => InfoItems.Add(new InfoItem { Caption = caption, Value = string.IsNullOrWhiteSpace(value) ? "—" : value });
}

public sealed class CpuViewModel : ComponentViewModelBase
{
    public CpuViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Processor"; }
    protected override ComponentType Component => ComponentType.Cpu;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        var c = snap.Cpu;
        Subtitle = c.Name;
        Add("Vendor", c.Vendor);
        Add("Model", c.Name);
        Add("Architecture", c.Architecture);
        Add("Socket", c.Socket);
        Add("Physical cores", c.PhysicalCores.ToString());
        Add("Logical processors", c.LogicalProcessors.ToString());
        Add("P-cores / E-cores", c.PerformanceCores.HasValue ? $"{c.PerformanceCores}/{c.EfficiencyCores}" : null);
        Add("Base clock", Formatting.Mhz(c.BaseClockMhz));
        Add("Max clock", Formatting.Mhz(c.MaxClockMhz));
        Add("L2 cache", c.L2CacheBytes.HasValue ? Formatting.Bytes((ulong)c.L2CacheBytes.Value) : null);
        Add("L3 cache", c.L3CacheBytes.HasValue ? Formatting.Bytes((ulong)c.L3CacheBytes.Value) : null);
        Add("TjMax", c.TjMaxCelsius.HasValue ? $"{c.TjMaxCelsius:F0} °C ({c.TjMaxSource})" : "Unknown");
        Add("Instructions", string.Join(", ", c.Instructions));
        Add("Virtualization", c.VirtualizationEnabled?.ToString());
    }
}

public sealed class GpuViewModel : ComponentViewModelBase
{
    public GpuViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Graphics"; }
    protected override ComponentType Component => ComponentType.Gpu;
    [ObservableProperty] private ObservableCollection<GpuInfo> _gpus = new();
    [ObservableProperty] private GpuInfo? _selectedGpu;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        Gpus = new ObservableCollection<GpuInfo>(snap.Gpus);
        SelectedGpu ??= Gpus.FirstOrDefault();
        ShowGpu(SelectedGpu);
    }
    partial void OnSelectedGpuChanged(GpuInfo? value) => RunOnUi(() =>
    {
        InfoItems.Clear();
        ShowGpu(value);
    });
    private void ShowGpu(GpuInfo? g)
    {
        if (g is null) { Add("Adapters", "None detected"); return; }
        Subtitle = g.Name;
        Add("Vendor", g.VendorName);
        Add("Model", g.Name);
        Add("Type", g.IsSoftwareAdapter ? "Software adapter" : g.IsIntegrated ? "Integrated" : "Discrete");
        Add("Dedicated memory", g.DedicatedMemoryBytes.HasValue ? Formatting.Bytes(g.DedicatedMemoryBytes.Value) : null);
        Add("Driver", g.DriverVersion);
        Add("Driver date", g.DriverDate?.ToString("yyyy-MM-dd"));
        Add("Thermal limit", g.ThermalLimitCelsius.HasValue ? $"{g.ThermalLimitCelsius:F0} °C ({g.ThermalLimitSource})" : "Unknown");
    }
}

public sealed class MemoryViewModel : ComponentViewModelBase
{
    public MemoryViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Memory"; }
    protected override ComponentType Component => ComponentType.Memory;
    [ObservableProperty] private ObservableCollection<MemoryModuleInfo> _modules = new();
    protected override void BuildInfo(MachineSnapshot snap)
    {
        var mem = snap.Memory;
        Subtitle = $"{Formatting.Bytes(mem.TotalBytes)} {mem.Technology}";
        Add("Total", Formatting.Bytes(mem.TotalBytes));
        Add("Available", Formatting.Bytes(mem.AvailableBytes));
        Add("Used", $"{mem.UsedPercent:F1}%");
        Add("Technology", mem.Technology.ToString());
        Add("Speed", mem.SpeedMtps.HasValue ? $"{mem.SpeedMtps} MT/s (≈{mem.SpeedMtps / 2.0:F0} MHz DRAM clock)" : null);
        Add("Slots", $"{mem.PopulatedSlots}/{mem.SlotCount}");
        Add("Channel mode", mem.ChannelMode);
        Modules = new ObservableCollection<MemoryModuleInfo>(mem.Modules);
    }
    [RelayCommand]
    private void OpenWindowsMemoryDiagnostic()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mdsched.exe") { UseShellExecute = true }); }
        catch (Exception ex) { Dialogs.ShowError("Cannot start", "Could not start Windows Memory Diagnostic.", ex.Message); }
    }
}

public sealed class StorageViewModel : ComponentViewModelBase
{
    public StorageViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Storage"; }
    protected override ComponentType Component => ComponentType.Storage;
    [ObservableProperty] private ObservableCollection<StorageInfo> _drives = new();
    [ObservableProperty] private StorageInfo? _selectedDrive;
    [ObservableProperty] private ObservableCollection<SmartAttribute> _attributes = new();
    protected override void BuildInfo(MachineSnapshot snap)
    {
        Drives = new ObservableCollection<StorageInfo>(snap.Storage);
        SelectedDrive ??= Drives.FirstOrDefault();
        ShowDrive(SelectedDrive);
    }
    partial void OnSelectedDriveChanged(StorageInfo? value) => RunOnUi(() =>
    {
        InfoItems.Clear();
        ShowDrive(value);
    });
    private void ShowDrive(StorageInfo? d)
    {
        if (d is null) { Add("Drives", "None detected"); return; }
        Subtitle = d.Model;
        Add("Model", d.Model);
        Add("Media", d.MediaType.ToString());
        Add("Interface", d.InterfaceType);
        Add("Size", Formatting.Bytes(d.SizeBytes));
        Add("Free", Formatting.Bytes(d.FreeBytes));
        Add("Firmware", d.Firmware);
        Add("Serial", Settings.Current.HideSerialNumbers ? Guard.MaskSerial(d.SerialNumber) : d.SerialNumber);
        Add("SMART", d.SmartOk.HasValue ? (d.SmartOk.Value ? "OK (no failure predicted)" : "FAILURE PREDICTED") : "Unknown");
        Add("Temperature", d.TemperatureCelsius.HasValue ? $"{d.TemperatureCelsius:F1} °C" : null);
        Add("Power-on count", d.PowerOnCount?.ToString());
        Add("Reallocated sectors", d.ReallocatedSectors?.ToString());
        Add("Pending sectors", d.PendingSectors?.ToString());
        Add("Uncorrectable errors", d.UncorrectableErrors?.ToString());
        Add("SSD used", d.PercentageUsed.HasValue ? $"{d.PercentageUsed:F0}% (remaining ≈{100 - d.PercentageUsed:F0}%)" : null);
        Attributes = new ObservableCollection<SmartAttribute>(d.Attributes);
    }
}

public sealed class MotherboardViewModel : ComponentViewModelBase
{
    public MotherboardViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Motherboard"; }
    protected override ComponentType Component => ComponentType.Motherboard;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        var b = snap.Motherboard;
        Subtitle = $"{b.Manufacturer} {b.Product}".Trim();
        Add("Manufacturer", b.Manufacturer);
        Add("Model", b.Product);
        Add("Version", b.Version);
        Add("BIOS vendor", b.BiosVendor);
        Add("BIOS version", b.BiosVersion);
        Add("BIOS date", b.BiosDate?.ToString("yyyy-MM-dd"));
        Add("Boot mode", b.IsUefi.HasValue ? (b.IsUefi.Value ? "UEFI" : "Legacy") : null);
        Add("Secure Boot", b.SecureBootEnabled?.ToString());
        Add("TPM", b.TpmStatus);
    }
}

public sealed class PowerViewModel : ComponentViewModelBase
{
    public PowerViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Power"; }
    protected override ComponentType Component => ComponentType.PowerSupply;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        Subtitle = "Consumption & voltages";
        var cpuW = Sensors.FindByKind(SensorKind.Power, ComponentType.Cpu).FirstOrDefault(s => s.Value.HasValue)?.Value;
        var gpuW = Sensors.FindByKind(SensorKind.Power, ComponentType.Gpu).FirstOrDefault(s => s.Value.HasValue)?.Value;
        Add("CPU package", cpuW.HasValue ? $"{cpuW:F1} W" : null);
        Add("GPU", gpuW.HasValue ? $"{gpuW:F1} W" : null);
        Add("Note", "Software readings are not wall-power measurements.");
        var v12 = Sensors.FindByKind(SensorKind.Voltage, ComponentType.Motherboard).FirstOrDefault(s => s.Descriptor.Name.Contains("12V"))?.Value;
        Add("+12V", v12.HasValue ? $"{v12:F3} V" : null);
        if (cpuW is null && gpuW is null)
            Add("Diagnosis", "Insufficient data for reliable PSU diagnostics");
    }
    [ObservableProperty] private string _psuModel = "";
    [ObservableProperty] private string _psuWatts = "";
    [RelayCommand]
    private void SavePsu()
    {
        StatusMessage = string.IsNullOrWhiteSpace(PsuModel) ? "Enter the PSU model." : $"PSU saved: {PsuModel} ({PsuWatts} W). Estimate is approximate.";
    }
}

public sealed class BatteryViewModel : ComponentViewModelBase
{
    public BatteryViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Battery"; }
    protected override ComponentType Component => ComponentType.Battery;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        var b = snap.Battery;
        if (b is null or { Present: false }) { Add("Battery", "Not present (desktop or no battery)"); return; }
        Subtitle = b.Name;
        Add("Manufacturer", b.Manufacturer);
        Add("Design capacity", b.DesignCapacityMwh.HasValue ? $"{b.DesignCapacityMwh} mWh" : null);
        Add("Full charge capacity", b.FullChargeCapacityMwh.HasValue ? $"{b.FullChargeCapacityMwh} mWh" : null);
        Add("Health", b.HealthPercent.HasValue ? $"{b.HealthPercent:F1}% (full/design×100)" : null);
        Add("Wear", b.WearPercent.HasValue ? $"{b.WearPercent:F1}%" : null);
        Add("Charge", b.ChargePercent.HasValue ? $"{b.ChargePercent}%" : null);
        Add("Power source", b.PowerSource.ToString());
        Add("Remaining", b.RemainingTime?.ToString(@"h\:mm"));
    }
}

public sealed class SystemViewModel : ComponentViewModelBase
{
    public SystemViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "System"; }
    protected override ComponentType Component => ComponentType.System;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        var s = snap.System;
        Subtitle = s.MachineName;
        Add("Computer", $"{s.SystemManufacturer} {s.SystemModel}".Trim());
        Add("OS", s.OsName);
        Add("Version", s.OsVersion);
        Add("Build", s.OsBuild);
        Add("64-bit", s.Is64Bit.ToString());
        Add("Chassis", s.Chassis.ToString());
        Add("Administrator", s.IsAdministrator ? "Yes" : "No");
        Add("App version", s.AppVersion);
    }
}

public sealed class CoolingViewModel : ComponentViewModelBase
{
    public CoolingViewModel(CompositeHardwareProvider h, ISensorService s, SettingsService st, DialogService d, NotificationService n, MachineState m)
        : base(h, s, st, d, n, m) { Title = "Cooling"; }
    protected override ComponentType Component => ComponentType.Cooling;
    protected override void BuildInfo(MachineSnapshot snap)
    {
        Subtitle = "Temperatures & fans";
        var cpuT = Sensors.FindByKind(SensorKind.Temperature, ComponentType.Cpu).Where(x => x.Value.HasValue).Select(x => x.Value!.Value).DefaultIfEmpty().Max();
        var gpuT = Sensors.FindByKind(SensorKind.Temperature, ComponentType.Gpu).Where(x => x.Value.HasValue).Select(x => x.Value!.Value).DefaultIfEmpty().Max();
        Add("CPU max", snap.Cpu.Name.Length > 0 ? $"{cpuT:F1} °C (limit {snap.Cpu.TjMaxCelsius?.ToString("F0") ?? "?"} °C)" : null);
        Add("GPU max", $"{gpuT:F1} °C");
        var fans = Sensors.FindByKind(SensorKind.FanSpeed, null).ToList();
        Add("Fans detected", fans.Count.ToString());
        foreach (var f in fans.Take(8))
            Add(f.Descriptor.Name, f.Value.HasValue ? $"{f.Value:F0} RPM" : "—");
        if (fans.Count == 0)
            Add("Note", "No fan sensors. 0 RPM alone is not a fault (Fan Stop).");
    }
}
