using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Core.Scoring;

namespace PCDoctorPro.Core.Diagnostics;

/// <summary>Rule-based recommendation engine. Every recommendation cites its basis.</summary>
public sealed class RecommendationEngine : IRecommendationEngine
{
    public IReadOnlyList<Recommendation> Analyze(DiagnosticSession session)
    {
        var list = new List<Recommendation>();
        AnalyzeStorage(session, list);
        AnalyzeMemory(session, list);
        AnalyzeCooling(session, list);
        AnalyzeBattery(session, list);
        AnalyzeCapacity(session, list);
        AnalyzeStability(session, list);
        AnalyzeSensors(session, list);
        return list
            .OrderByDescending(r => r.Severity)
            .ThenByDescending(r => r.Confidence)
            .ToList();
    }

    public IReadOnlyList<Recommendation> AnalyzeLive(MachineSnapshot machine, IReadOnlyList<SensorReading> sensors)
    {
        var list = new List<Recommendation>();
        var cpuTemps = sensors.Where(s => s.Component == ComponentType.Cpu && s.Descriptor.Kind == SensorKind.Temperature && s.Value.HasValue).ToList();
        if (cpuTemps.Count > 0)
        {
            var max = cpuTemps.Max(s => s.Value!.Value);
            if (max >= 90)
                list.Add(new Recommendation
                {
                    Title = "High CPU temperature",
                    Severity = Severity.Warning, Component = ComponentType.Cpu,
                    ObservedValue = $"{max:F1} °C",
                    ExpectedRange = "Below 80 °C in typical loads",
                    Description = "The processor is running hot. Sustained high temperatures reduce boost clocks and may shorten component lifespan.",
                    PossibleCauses = new[] { "Dust-clogged heatsink or fans", "Poor case airflow", "Improperly mounted cooler", "High ambient temperature", "Aggressive fan-stop profile" },
                    Consequences = new[] { "Thermal throttling", "Lower sustained performance", "System instability under load" },
                    Actions = new[] { "Check heatsink and fans for dust", "Verify case ventilation", "Run the Cooling check for a full analysis", "Contact a service center if temperatures stay high after cleaning" },
                    Confidence = 0.7, Basis = $"Live CPU sensor maximum {max:F1} °C.", RuleId = "LIVE_CPU_TEMP"
                });
        }
        var gpuTemps = sensors.Where(s => s.Component == ComponentType.Gpu && s.Descriptor.Kind == SensorKind.Temperature && s.Value.HasValue).ToList();
        if (gpuTemps.Count > 0)
        {
            var max = gpuTemps.Max(s => s.Value!.Value);
            if (max >= 85)
                list.Add(new Recommendation
                {
                    Title = "High GPU temperature", Severity = Severity.Warning, Component = ComponentType.Gpu,
                    ObservedValue = $"{max:F1} °C", ExpectedRange = "Below 80 °C in typical loads",
                    Description = "The graphics card is running hot.",
                    PossibleCauses = new[] { "Dust in GPU heatsink", "Fan-stop mode", "Poor case airflow", "Aged thermal interface" },
                    Consequences = new[] { "GPU boost reduction", "Lower frame rates" },
                    Actions = new[] { "Check GPU fans", "Improve case airflow", "Run the Cooling check" },
                    Confidence = 0.65, Basis = $"Live GPU sensor maximum {max:F1} °C.", RuleId = "LIVE_GPU_TEMP"
                });
        }
        if (machine.Memory is { TotalBytes: > 0 } m && m.UsedPercent >= 90)
            list.Add(new Recommendation
            {
                Title = "Memory pressure", Severity = Severity.Warning, Component = ComponentType.Memory,
                ObservedValue = $"{m.UsedPercent:F0}% used",
                Description = "Almost all RAM is in use. The system may page to disk and feel slow.",
                PossibleCauses = new[] { "Too many open applications", "Memory leak in an application", "Insufficient installed RAM" },
                Actions = new[] { "Close unused applications", "Consider adding more RAM" },
                Confidence = 0.6, Basis = $"Memory used {m.UsedPercent:F1}%.", RuleId = "LIVE_RAM_PRESSURE"
            });
        return list;
    }

    private static void AnalyzeStorage(DiagnosticSession s, List<Recommendation> out_)
    {
        foreach (var d in s.Machine.Storage)
        {
            if (d.CriticalWarnings.Count > 0 || d.SmartOk == false)
                out_.Add(new Recommendation
                {
                    Title = $"Drive reports critical health warnings: {d.Model}",
                    Severity = Severity.Critical, Component = ComponentType.Storage,
                    ObservedValue = string.Join("; ", d.CriticalWarnings),
                    Description = "The drive firmware reports critical health warnings or predicts failure. Back up important data immediately.",
                    PossibleCauses = new[] { "Worn flash memory", "Failing magnetic media", "Controller issues" },
                    Consequences = new[] { "Sudden data loss", "System boot failure" },
                    Actions = new[] { "Back up important data now", "Replace the drive", "Do not run write benchmarks on this drive" },
                    Confidence = 0.9, Basis = "NVMe critical warnings / SMART failure prediction.", RuleId = "STORAGE_CRITICAL"
                });
            if (d.PercentageUsed is >= 90)
                out_.Add(new Recommendation
                {
                    Title = $"SSD endurance nearly exhausted: {d.Model}",
                    Severity = Severity.Error, Component = ComponentType.Storage,
                    ObservedValue = $"{d.PercentageUsed:F0}% used",
                    Description = "The SSD has consumed most of its rated write endurance. Plan a replacement.",
                    Actions = new[] { "Back up data", "Plan SSD replacement", "Reduce unnecessary writes" },
                    Confidence = 0.85, Basis = $"Percentage used {d.PercentageUsed:F1}%.", RuleId = "STORAGE_WEAR"
                });
            if (d.ReallocatedSectors.GetValueOrDefault() > 50 || d.PendingSectors.GetValueOrDefault() > 0 || d.UncorrectableErrors.GetValueOrDefault() > 0)
                out_.Add(new Recommendation
                {
                    Title = $"Drive media errors: {d.Model}",
                    Severity = Severity.Error, Component = ComponentType.Storage,
                    ObservedValue = $"Reallocated {d.ReallocatedSectors ?? 0}, pending {d.PendingSectors ?? 0}, uncorrectable {d.UncorrectableErrors ?? 0}",
                    Description = "The drive reports defective sectors or uncorrectable errors. This is a sign of a deteriorating drive.",
                    Actions = new[] { "Back up data", "Check drive cables and cooling", "Replace the drive if counters grow" },
                    Confidence = 0.8, Basis = "SMART media error counters.", RuleId = "STORAGE_MEDIA_ERRORS"
                });
            if (d.TemperatureCelsius is >= 70)
                out_.Add(new Recommendation
                {
                    Title = $"Drive overheating: {d.Model}",
                    Severity = Severity.Warning, Component = ComponentType.Storage,
                    ObservedValue = $"{d.TemperatureCelsius:F1} °C",
                    Description = "The drive is running hot, which can cause throttling and errors.",
                    PossibleCauses = new[] { "Missing heatsink (NVMe)", "No airflow over the drive", "Sustained heavy workload" },
                    Actions = new[] { "Add a heatsink", "Improve airflow", "Avoid long write tests until cooled" },
                    Confidence = 0.7, Basis = $"Drive temperature {d.TemperatureCelsius:F1} °C.", RuleId = "STORAGE_TEMP"
                });
        }
    }

    private static void AnalyzeMemory(DiagnosticSession s, List<Recommendation> out_)
    {
        var mem = s.Results.OfType<MemoryTestResult>().ToList();
        var errors = mem.Sum(m => m.Errors);
        if (errors > 0)
            out_.Add(new Recommendation
            {
                Title = "Memory integrity errors detected",
                Severity = Severity.Critical, Component = ComponentType.Memory,
                ObservedValue = $"{errors} error(s) in tested region",
                Description = "Read/write verification of the allocated test region failed. This indicates faulty RAM, unstable memory settings, or an overheating memory subsystem. Only the allocated region was tested, not the entire physical RAM.",
                PossibleCauses = new[] { "Faulty memory module", "Unstable XMP/EXPO profile", "Insufficient memory voltage", "Overheating" },
                Consequences = new[] { "Crashes and data corruption", "Failed installations and updates" },
                Actions = new[] { "Run Windows Memory Diagnostic for full coverage", "Disable XMP/EXPO and retest", "Test modules one by one", "Contact a service center" },
                Confidence = 0.9, Basis = $"{errors} verification error(s).", RuleId = "MEM_ERRORS"
            });
        if (s.Machine.Memory is { TotalBytes: > 0 } m)
        {
            var gb = m.TotalBytes / 1024.0 / 1024 / 1024;
            if (gb < 8)
                out_.Add(new Recommendation
                {
                    Title = "Low installed memory",
                    Severity = Severity.Warning, Component = ComponentType.Memory,
                    ObservedValue = $"{gb:F1} GB",
                    Description = "Less than 8 GB of RAM limits modern applications and games.",
                    Actions = new[] { "Consider upgrading memory" },
                    Confidence = 0.6, Basis = $"Total RAM {gb:F1} GB.", RuleId = "MEM_LOW"
                });
        }
    }

    private static void AnalyzeCooling(DiagnosticSession s, List<Recommendation> out_)
    {
        foreach (var c in s.Results.OfType<CoolingTestResult>())
        {
            if (c.ThrottlingDetected)
                out_.Add(new Recommendation
                {
                    Title = $"Confirmed thermal throttling: {c.ComponentName}",
                    Severity = Severity.Error, Component = c.Component,
                    ObservedValue = $"Max {c.MaxTempC:F1} °C, evidence {c.ThrottleEvidence}",
                    Description = "Performance was limited by temperature during the test. Frequency, power and temperature readings together confirm throttling (not frequency alone).",
                    PossibleCauses = new[] { "Dust-clogged cooler", "Dried or poorly applied thermal interface (unverified)", "Poor case airflow", "Failing fan", "High ambient temperature" },
                    Actions = new[] { "Clean the cooler and fans", "Verify fan operation", "Improve case airflow", "Re-run the cooling check after servicing" },
                    Confidence = 0.85, Basis = $"Throttle evidence: {c.ThrottleEvidence}.", RuleId = "COOL_THROTTLE"
                });
            else if (c.HeadroomC is < 10)
                out_.Add(new Recommendation
                {
                    Title = $"Small thermal headroom: {c.ComponentName}",
                    Severity = Severity.Warning, Component = c.Component,
                    ObservedValue = $"Headroom {c.HeadroomC:F1} °C (max {c.MaxTempC:F1} °C)",
                    Description = "The component runs close to its thermal limit under load. There is little margin for hot days or dust accumulation.",
                    Actions = new[] { "Clean dust filters", "Check fan curves", "Improve case airflow" },
                    Confidence = 0.7, Basis = $"Headroom {c.HeadroomC:F1} °C.", RuleId = "COOL_HEADROOM"
                });
            if (c.PerformanceLossPct is > 10)
                out_.Add(new Recommendation
                {
                    Title = $"Performance drops under sustained load: {c.ComponentName}",
                    Severity = Severity.Warning, Component = c.Component,
                    ObservedValue = $"Loss {c.PerformanceLossPct:F1}%",
                    Description = "Sustained performance is notably lower than initial performance, a typical sign of heat-induced limits.",
                    Actions = new[] { "Improve cooling", "Check power limits and fan behavior" },
                    Confidence = 0.65, Basis = $"Loss {c.PerformanceLossPct:F1}%.", RuleId = "COOL_SUSTAINED"
                });
        }
    }

    private static void AnalyzeBattery(DiagnosticSession s, List<Recommendation> out_)
    {
        var b = s.Machine.Battery;
        if (b is { Present: true, WearPercent: { } wear })
        {
            if (wear >= 40)
                out_.Add(new Recommendation
                {
                    Title = "Battery heavily worn",
                    Severity = Severity.Warning, Component = ComponentType.Battery,
                    ObservedValue = $"Wear {wear:F1}% (health {b.HealthPercent:F1}%)",
                    Description = "The battery holds significantly less charge than its design capacity. Runtime on battery will be short.",
                    Actions = new[] { "Consider battery replacement", "Avoid full discharges", "Calibrate the battery gauge" },
                    Confidence = 0.75, Basis = $"Full {b.FullChargeCapacityMwh} / design {b.DesignCapacityMwh} mWh.", RuleId = "BAT_WEAR"
                });
            else if (wear >= 25)
                out_.Add(new Recommendation
                {
                    Title = "Battery moderately worn",
                    Severity = Severity.Info, Component = ComponentType.Battery,
                    ObservedValue = $"Wear {wear:F1}%",
                    Description = "Battery capacity has degraded moderately.",
                    Actions = new[] { "Monitor capacity over time" },
                    Confidence = 0.7, Basis = $"Wear {wear:F1}%.", RuleId = "BAT_WEAR_MODERATE"
                });
        }
    }

    private static void AnalyzeCapacity(DiagnosticSession s, List<Recommendation> out_)
    {
        foreach (var d in s.Machine.Storage.Where(d => d.SizeBytes > 0))
        {
            var freePct = (double)d.FreeBytes / d.SizeBytes * 100;
            if (freePct < 10)
                out_.Add(new Recommendation
                {
                    Title = $"Low free space: {d.Model}",
                    Severity = Severity.Warning, Component = ComponentType.Storage,
                    ObservedValue = $"{freePct:F1}% free",
                    Description = "Very low free space hurts performance, updates and SSD endurance.",
                    Actions = new[] { "Free up disk space", "Move large files to another drive" },
                    Confidence = 0.8, Basis = $"Free {freePct:F1}%.", RuleId = "DISK_SPACE"
                });
        }
    }

    private static void AnalyzeStability(DiagnosticSession s, List<Recommendation> out_)
    {
        var failed = s.Results.Count(r => r.Status is TestStatus.Failed or TestStatus.SafetyStopped);
        if (failed > 0)
            out_.Add(new Recommendation
            {
                Title = "Some tests failed or were safety-stopped",
                Severity = Severity.Error, Component = ComponentType.System,
                ObservedValue = $"{failed} test(s)",
                Description = "Failures or safety stops indicate instability, overheating or hardware faults. Review the per-test details before trusting the scores.",
                Actions = new[] { "Review failed test details", "Check cooling", "Re-run failing tests individually" },
                Confidence = 0.8, Basis = $"{failed} failed/safety-stopped test(s).", RuleId = "STABILITY_FAILURES"
            });
        var cpuLoss = s.Results.OfType<CpuTestResult>().Where(c => c.WarmupLossPct is > 15).ToList();
        if (cpuLoss.Count > 0)
            out_.Add(new Recommendation
            {
                Title = "CPU performance degrades after warm-up",
                Severity = Severity.Warning, Component = ComponentType.Cpu,
                ObservedValue = $"{cpuLoss.Average(c => c.WarmupLossPct!.Value):F1}% loss",
                Description = "Performance measured after warm-up is much lower than cold performance.",
                Actions = new[] { "Run the cooling check", "Check power plan and cooling" },
                Confidence = 0.6, Basis = "Warm-up comparison.", RuleId = "CPU_WARMUP_LOSS"
            });
    }

    private static void AnalyzeSensors(DiagnosticSession s, List<Recommendation> out_)
    {
        var sensors = s.Machine.Sensors;
        if (sensors.Count == 0)
        {
            out_.Add(new Recommendation
            {
                Title = "No hardware sensors available",
                Severity = Severity.Info, Component = ComponentType.System,
                ObservedValue = "0 sensors",
                Description = "No temperature, load or fan sensors were detected. Monitoring and safety limits are unavailable for load tests; heavy stress tests are blocked until at least critical sensors respond.",
                PossibleCauses = new[] { "Unsupported motherboard/EC", "Sensors require administrator rights", "Virtual machine without passthrough" },
                Actions = new[] { "Restart the app as administrator", "Check for chipset driver updates" },
                Confidence = 0.8, Basis = "Empty sensor list.", RuleId = "SENSORS_NONE"
            });
            return;
        }
        var hasCpuTemp = sensors.Any(x => x.Component == ComponentType.Cpu && x.Kind == SensorKind.Temperature && x.Value.HasValue);
        var hasGpuTemp = sensors.Any(x => x.Component == ComponentType.Gpu && x.Kind == SensorKind.Temperature && x.Value.HasValue);
        if (!hasCpuTemp)
            out_.Add(new Recommendation
            {
                Title = "CPU temperature sensor unavailable",
                Severity = Severity.Warning, Component = ComponentType.Cpu,
                ObservedValue = "No readings",
                Description = "CPU temperature cannot be monitored, so thermal safety cannot be guaranteed during load tests.",
                Actions = new[] { "Restart as administrator", "Update chipset drivers" },
                Confidence = 0.75, Basis = "No CPU temperature readings.", RuleId = "SENSORS_CPU_TEMP"
            });
        var discrete = s.Machine.Gpus.Any(g => !g.IsIntegrated && !g.IsSoftwareAdapter);
        if (discrete && !hasGpuTemp)
            out_.Add(new Recommendation
            {
                Title = "GPU temperature sensor unavailable",
                Severity = Severity.Warning, Component = ComponentType.Gpu,
                ObservedValue = "No readings",
                Description = "Discrete GPU temperature cannot be monitored.",
                Actions = new[] { "Update graphics drivers", "Restart as administrator" },
                Confidence = 0.7, Basis = "No GPU temperature readings.", RuleId = "SENSORS_GPU_TEMP"
            });
    }
}
