using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Optimization;

public enum TweakRisk { Safe, Moderate, Advanced }
public enum TweakImpact { Low, Medium, High }

public abstract class Tweak
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public TweakImpact Impact { get; init; } = TweakImpact.Medium;
    public TweakRisk Risk { get; init; } = TweakRisk.Safe;
    public bool RequiresReboot { get; init; }
    public virtual bool Revertible => true;
    /// <summary>Одноразовое действие (например, очистка) — не имеет состояния «применено».</summary>
    public virtual bool IsAction => false;

    public Func<SystemInfo, string?>? NotApplicable { get; init; }
    public Func<SystemInfo, bool>? RecommendedWhen { get; init; }

    public string? NotApplicableReason(SystemInfo s) => NotApplicable?.Invoke(s);
    public bool IsRecommended(SystemInfo s) => NotApplicableReason(s) == null && (RecommendedWhen?.Invoke(s) ?? Risk == TweakRisk.Safe);

    public abstract bool IsApplied();
    /// <summary>Применяет твик. Возвращает текст результата для журнала.</summary>
    public abstract string Apply(TweakBackup backup);
    public abstract void Revert(TweakBackup backup);

    public string ImpactText => Impact switch { TweakImpact.High => "Высокий эффект", TweakImpact.Medium => "Средний эффект", _ => "Небольшой эффект" };
    public string RiskText => Risk switch { TweakRisk.Safe => "Безопасно", TweakRisk.Moderate => "Умеренно", _ => "Для опытных" };
}

public sealed record RegValue(RegistryHive Hive, string Path, string Name, object Value, RegistryValueKind Kind = RegistryValueKind.DWord)
{
    public static RegValue Cu(string path, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord) => new(RegistryHive.CurrentUser, path, name, value, kind);
    public static RegValue Lm(string path, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord) => new(RegistryHive.LocalMachine, path, name, value, kind);
}

/// <summary>Твик из набора значений реестра.</summary>
public sealed class RegistryTweak : Tweak
{
    public required RegValue[] Values { get; init; }
    public Action? AfterApply { get; init; }

    public override bool IsApplied() => Values.All(v => Reg.ValueEquals(Reg.Get(v.Hive, v.Path, v.Name), v.Value));

    public override string Apply(TweakBackup backup)
    {
        foreach (var v in Values)
            Reg.Set(backup, Id, v.Hive, v.Path, v.Name, v.Value, v.Kind);
        AfterApply?.Invoke();
        return $"изменено параметров реестра: {Values.Length}";
    }

    public override void Revert(TweakBackup backup)
    {
        foreach (var e in backup.For(Id).Where(e => e.Kind == "Registry"))
            Reg.Restore(e);
        AfterApply?.Invoke();
    }
}

/// <summary>Изменение типа запуска служб Windows.</summary>
public sealed class ServiceTweak : Tweak
{
    /// <summary>Имя службы → тип запуска (2 авто, 3 вручную, 4 отключена).</summary>
    public required Dictionary<string, int> Services { get; init; }

    private const string ServicesPath = @"SYSTEM\CurrentControlSet\Services\";

    public override bool IsApplied() => Services.All(s =>
    {
        var v = Reg.Get(RegistryHive.LocalMachine, ServicesPath + s.Key, "Start");
        return v == null || (v is int i && i == s.Value); // нет службы — считаем применённым
    });

    public override string Apply(TweakBackup backup)
    {
        int changed = 0;
        foreach (var (name, start) in Services)
        {
            if (Reg.Get(RegistryHive.LocalMachine, ServicesPath + name, "Start") == null) continue; // службы нет в системе
            Reg.Set(backup, Id, RegistryHive.LocalMachine, ServicesPath + name, "Start", start, RegistryValueKind.DWord);
            changed++;
            if (start == 4) StopService(name);
        }
        return $"служб изменено: {changed}";
    }

    public override void Revert(TweakBackup backup)
    {
        foreach (var e in backup.For(Id).Where(e => e.Kind == "Registry"))
        {
            Reg.Restore(e);
            if (e.Existed && e.Value == "2")
            {
                var svc = e.Path.Split('\\').Last();
                try
                {
                    using var sc = new ServiceController(svc);
                    if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                }
                catch { /* ignore */ }
            }
        }
    }

    private static void StopService(string name)
    {
        try
        {
            using var sc = new ServiceController(name);
            if (sc.Status != ServiceControllerStatus.Stopped && sc.CanStop)
            {
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Не удалось остановить службу {name}: {ex.Message}");
        }
    }
}

/// <summary>
/// Собственная схема питания на базе «Максимальная производительность»:
/// минимальное состояние CPU 100%, без парковки ядер, без энергосбережения PCIe/USB/дисков.
/// </summary>
public sealed class PowerPlanTweak : Tweak
{
    private const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    private const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string PlanName = "PC Doctor — Игровой";

    private static readonly Regex GuidRx = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

    private static string Powercfg(string args) => Shell.Run(Shell.System32("powercfg.exe"), args, 20000).Output;

    public static string? ActiveSchemeGuid() => GuidRx.Match(Powercfg("/getactivescheme")) is { Success: true } m ? m.Value.ToLowerInvariant() : null;

    public override bool IsApplied()
    {
        var created = TweakBackup.Instance.For(Id).FirstOrDefault(e => e.Kind == "PowerPlan")?.Name;
        return created != null && string.Equals(ActiveSchemeGuid(), created, StringComparison.OrdinalIgnoreCase);
    }

    public override string Apply(TweakBackup backup)
    {
        var list = backup.For(Id);
        var existing = list.FirstOrDefault(e => e.Kind == "PowerPlan");
        string previous = ActiveSchemeGuid() ?? "381b4222-f694-41f0-9685-ff5bb260df2e";
        string? guid = existing?.Name;

        // Схема уже создана ранее и существует — просто активируем
        if (guid != null && !Powercfg("/list").Contains(guid, StringComparison.OrdinalIgnoreCase)) guid = null;

        if (guid == null)
        {
            var output = Powercfg($"/duplicatescheme {Ultimate}");
            var m = GuidRx.Match(output);
            if (!m.Success) m = GuidRx.Match(Powercfg($"/duplicatescheme {High}"));
            if (!m.Success) throw new InvalidOperationException("Не удалось создать схему питания: " + output.Trim());
            guid = m.Value.ToLowerInvariant();
            Powercfg($"/changename {guid} \"{PlanName}\" \"Создано PC Doctor: максимум производительности для игр\"");
            list.RemoveAll(e => e.Kind == "PowerPlan");
            list.Add(new BackupEntry { Kind = "PowerPlan", Name = guid, Value = previous });
            backup.Save();
        }

        foreach (var mode in new[] { "/setacvalueindex", "/setdcvalueindex" })
        {
            Powercfg($"{mode} {guid} SUB_PROCESSOR PROCTHROTTLEMIN 100");
            Powercfg($"{mode} {guid} SUB_PROCESSOR PROCTHROTTLEMAX 100");
            Powercfg($"{mode} {guid} SUB_PROCESSOR CPMINCORES 100");     // без парковки ядер
            Powercfg($"{mode} {guid} SUB_PROCESSOR PERFBOOSTMODE 2");    // агрессивный турбобуст
            Powercfg($"{mode} {guid} SUB_PROCESSOR IDLEDISABLE 0");
            Powercfg($"{mode} {guid} SUB_PCIEXPRESS ASPM 0");            // без энергосбережения PCIe
            Powercfg($"{mode} {guid} 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0"); // USB suspend
            Powercfg($"{mode} {guid} SUB_DISK DISKIDLE 0");
        }
        Powercfg($"/setactive {guid}");
        return $"активирована схема «{PlanName}»";
    }

    public override void Revert(TweakBackup backup)
    {
        var e = backup.For(Id).FirstOrDefault(x => x.Kind == "PowerPlan");
        if (e == null) return;
        Powercfg($"/setactive {e.Value}");
        Powercfg($"/delete {e.Name}");
    }
}

/// <summary>Твик через команды (с проверкой состояния).</summary>
public sealed class CommandTweak : Tweak
{
    public required Func<bool> Check { get; init; }
    public required Func<string> DoApply { get; init; }
    public required Action DoRevert { get; init; }

    public override bool IsApplied()
    {
        try { return Check(); } catch { return false; }
    }

    public override string Apply(TweakBackup backup)
    {
        var res = DoApply();
        backup.For(Id).Add(new BackupEntry { Kind = "Value", Name = Id, Value = "applied" });
        backup.Save();
        return res;
    }

    public override void Revert(TweakBackup backup) => DoRevert();
}

/// <summary>Одноразовое действие (очистка и т.п.).</summary>
public sealed class ActionTweak : Tweak
{
    public required Func<string> Run { get; init; }
    public override bool Revertible => false;
    public override bool IsAction => true;
    public override bool IsApplied() => false;
    public override string Apply(TweakBackup backup) => Run();
    public override void Revert(TweakBackup backup) { }
}

/// <summary>Произвольный твик реестра с вычисляемыми значениями (интерфейсы сети, строки DirectX).</summary>
public sealed class DynamicRegistryTweak : Tweak
{
    public required Func<IEnumerable<RegValue>> Values { get; init; }

    public override bool IsApplied()
    {
        var values = Values().ToList();
        return values.Count > 0 && values.All(v => Reg.ValueEquals(Reg.Get(v.Hive, v.Path, v.Name), v.Value));
    }

    public override string Apply(TweakBackup backup)
    {
        int n = 0;
        foreach (var v in Values())
        {
            Reg.Set(backup, Id, v.Hive, v.Path, v.Name, v.Value, v.Kind);
            n++;
        }
        return $"изменено параметров: {n}";
    }

    public override void Revert(TweakBackup backup)
    {
        foreach (var e in backup.For(Id).Where(e => e.Kind == "Registry"))
            Reg.Restore(e);
    }
}
