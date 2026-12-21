using Microsoft.Win32;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Optimization;

public sealed class BackupEntry
{
    public string Kind { get; set; } = "Registry"; // Registry | Service | PowerPlan | Value
    public string Hive { get; set; } = "";
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Existed { get; set; }
    public string? ValueKind { get; set; }
    public string? Value { get; set; }
}

/// <summary>Хранилище исходных значений, изменённых твиками (для полного отката).</summary>
public sealed class TweakBackup
{
    public Dictionary<string, List<BackupEntry>> Entries { get; set; } = new();
    public Dictionary<string, DateTime> AppliedAt { get; set; } = new();

    private static TweakBackup? _instance;
    public static TweakBackup Instance => _instance ??= Json.Load<TweakBackup>(AppPaths.BackupFile) ?? new TweakBackup();

    public void Save() => Json.Save(AppPaths.BackupFile, this);

    public List<BackupEntry> For(string tweakId)
    {
        if (!Entries.TryGetValue(tweakId, out var list))
            Entries[tweakId] = list = new List<BackupEntry>();
        return list;
    }

    public bool Has(string tweakId) => Entries.TryGetValue(tweakId, out var l) && l.Count > 0 || AppliedAt.ContainsKey(tweakId);

    public void MarkApplied(string tweakId)
    {
        AppliedAt[tweakId] = DateTime.Now;
        Save();
    }

    public void Clear(string tweakId)
    {
        Entries.Remove(tweakId);
        AppliedAt.Remove(tweakId);
        Save();
    }
}

public static class Reg
{
    public static RegistryKey Base(RegistryHive hive) => RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);

    public static RegistryHive ParseHive(string s) => s switch
    {
        "HKCU" => RegistryHive.CurrentUser,
        "HKLM" => RegistryHive.LocalMachine,
        "HKU" => RegistryHive.Users,
        _ => RegistryHive.LocalMachine,
    };

    public static string HiveName(RegistryHive h) => h switch
    {
        RegistryHive.CurrentUser => "HKCU",
        RegistryHive.LocalMachine => "HKLM",
        RegistryHive.Users => "HKU",
        _ => "HKLM",
    };

    public static object? Get(RegistryHive hive, string path, string name)
    {
        try
        {
            using var b = Base(hive);
            using var k = b.OpenSubKey(path);
            return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch { return null; }
    }

    /// <summary>Записывает значение, предварительно сохранив исходное (только при первой записи).</summary>
    public static void Set(TweakBackup backup, string tweakId, RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
    {
        var list = backup.For(tweakId);
        string hiveName = HiveName(hive);
        if (!list.Any(e => e.Kind == "Registry" && e.Hive == hiveName && e.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && e.Name == name))
        {
            var entry = new BackupEntry { Kind = "Registry", Hive = hiveName, Path = path, Name = name };
            using (var b = Base(hive))
            using (var k = b.OpenSubKey(path))
            {
                var old = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (old != null)
                {
                    entry.Existed = true;
                    var oldKind = k!.GetValueKind(name);
                    entry.ValueKind = oldKind.ToString();
                    entry.Value = Serialize(old, oldKind);
                }
            }
            list.Add(entry);
            backup.Save();
        }

        using var baseKey = Base(hive);
        using var key = baseKey.CreateSubKey(path, true);
        key.SetValue(name, value, kind);
    }

    public static void Restore(BackupEntry e)
    {
        var hive = ParseHive(e.Hive);
        using var b = Base(hive);
        if (!e.Existed)
        {
            using var k = b.OpenSubKey(e.Path, true);
            k?.DeleteValue(e.Name, false);
            return;
        }
        var kind = Enum.TryParse<RegistryValueKind>(e.ValueKind, out var vk) ? vk : RegistryValueKind.String;
        using var key = b.CreateSubKey(e.Path, true);
        key.SetValue(e.Name, Deserialize(e.Value, kind), kind);
    }

    private static string Serialize(object value, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.Binary => Convert.ToBase64String((byte[])value),
        RegistryValueKind.MultiString => string.Join("\u0001", (string[])value),
        RegistryValueKind.DWord => Convert.ToInt32(value).ToString(),
        RegistryValueKind.QWord => Convert.ToInt64(value).ToString(),
        _ => value.ToString() ?? "",
    };

    private static object Deserialize(string? s, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.Binary => Convert.FromBase64String(s ?? ""),
        RegistryValueKind.MultiString => (s ?? "").Split('\u0001'),
        RegistryValueKind.DWord => int.Parse(s ?? "0"),
        RegistryValueKind.QWord => long.Parse(s ?? "0"),
        _ => s ?? "",
    };

    public static bool ValueEquals(object? current, object expected)
    {
        if (current == null) return false;
        return expected switch
        {
            int i => current is int c && c == i,
            uint u => current is int c2 && unchecked((uint)c2) == u,
            long l => current is long c3 && c3 == l,
            string s => string.Equals(current.ToString(), s, StringComparison.OrdinalIgnoreCase),
            byte[] bytes => current is byte[] cb && cb.SequenceEqual(bytes),
            _ => Equals(current, expected),
        };
    }
}
