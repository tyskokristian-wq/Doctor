using System.Runtime.InteropServices;
using Microsoft.Win32;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Services;

namespace PCDoctor.Core.Optimization;

public static class TweakCatalog
{
    public const string CatPower = "Питание и процессор";
    public const string CatGaming = "Игровой режим и графика";
    public const string CatScheduler = "Приоритеты и планировщик";
    public const string CatBackground = "Фоновая активность";
    public const string CatInterface = "Интерфейс и ввод";
    public const string CatNetwork = "Сеть";
    public const string CatStorage = "Накопители и очистка";

    private const string MmPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string GamesTask = MmPath + @"\Tasks\Games";

    private static List<Tweak>? _all;
    public static IReadOnlyList<Tweak> All => _all ??= Build();

    public static Tweak? Get(string id) => All.FirstOrDefault(t => t.Id == id);

    private static List<Tweak> Build() => new()
    {
        // ------------------------------------------------------------ Питание
        new PowerPlanTweak
        {
            Id = "power_plan", Category = CatPower, Impact = TweakImpact.High,
            Title = "Игровая схема питания",
            Description = "Создаёт схему на базе «Максимальная производительность»: процессор всегда на полной частоте, " +
                          "отключена парковка ядер, энергосбережение PCIe (видеокарта), USB и дисков. Убирает задержки разгона частоты — меньше микрофризов.",
        },
        new RegistryTweak
        {
            Id = "power_throttling", Category = CatPower, Impact = TweakImpact.Medium,
            Title = "Отключить Power Throttling",
            Description = "Windows не будет урезать производительность фоновых процессов (лаунчеры, Discord, стриминг) ради экономии энергии.",
            Values = new[] { RegValue.Lm(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1) },
        },

        // ------------------------------------------------------------ Игры и графика
        new RegistryTweak
        {
            Id = "game_mode", Category = CatGaming, Impact = TweakImpact.Medium,
            Title = "Включить игровой режим Windows",
            Description = "Игре отдаётся приоритет по ресурсам CPU/GPU, Центр обновления не ставит драйверы и не показывает уведомления во время игры.",
            Values = new[]
            {
                RegValue.Cu(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1),
                RegValue.Cu(@"Software\Microsoft\GameBar", "AllowAutoGameMode", 1),
            },
        },
        new RegistryTweak
        {
            Id = "game_dvr", Category = CatGaming, Impact = TweakImpact.High,
            Title = "Отключить Xbox Game DVR (фоновую запись)",
            Description = "Фоновая запись игрового процесса постоянно занимает видеокодер и память и снижает FPS до 5–10%. Скриншоты через Win+Alt+PrtSc останутся.",
            Values = new[]
            {
                RegValue.Cu(@"System\GameConfigStore", "GameDVR_Enabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0),
                RegValue.Cu(@"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0),
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0),
            },
        },
        new RegistryTweak
        {
            Id = "hags", Category = CatGaming, Impact = TweakImpact.Medium, RequiresReboot = true,
            Title = "Аппаратное планирование GPU (HAGS)",
            Description = "Видеокарта сама управляет своей памятью и очередью кадров — меньше нагрузки на процессор и задержка ввода. " +
                          "Особенно полезно для 4-ядерных CPU. Требует перезагрузки.",
            Values = new[] { RegValue.Lm(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2) },
            NotApplicable = s => s.OsBuild < 19041 ? "нужна Windows 10 версии 2004 или новее" :
                                 !s.IsNvidia && !s.GpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "видеокарта не поддерживает HAGS" : null,
        },
        new RegistryTweak
        {
            Id = "fso", Category = CatGaming, Impact = TweakImpact.Medium, Risk = TweakRisk.Moderate,
            Title = "Отключить оптимизацию во весь экран (FSO)",
            Description = "Игры в полноэкранном режиме получают настоящий эксклюзивный fullscreen. В части старых DirectX 9/11 игр это повышает FPS и снижает задержку ввода. " +
                          "Альт-таб может стать чуть медленнее.",
            Values = new[]
            {
                RegValue.Cu(@"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2),
                RegValue.Cu(@"System\GameConfigStore", "GameDVR_FSEBehavior", 2),
                RegValue.Cu(@"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1),
                RegValue.Cu(@"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 1),
                RegValue.Cu(@"System\GameConfigStore", "GameDVR_EFSEFeatureFlags", 0),
            },
        },
        new DynamicRegistryTweak
        {
            Id = "windowed_opt", Category = CatGaming, Impact = TweakImpact.Medium,
            Title = "Оптимизация оконных игр (Windows 11)",
            Description = "Включает современную модель вывода кадров (flip model) для игр в окне и в «окне без рамки» — меньше задержка, выше FPS, работает VRR.",
            NotApplicable = s => s.IsWindows11 ? null : "только для Windows 11",
            Values = () =>
            {
                const string path = @"Software\Microsoft\DirectX\UserGpuPreferences";
                var current = Reg.Get(RegistryHive.CurrentUser, path, "DirectXUserGlobalSettings")?.ToString() ?? "";
                var parts = current.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
                int idx = parts.FindIndex(p => p.StartsWith("SwapEffectUpgradeEnable=", StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) parts[idx] = "SwapEffectUpgradeEnable=1";
                else parts.Add("SwapEffectUpgradeEnable=1");
                return new[] { RegValue.Cu(path, "DirectXUserGlobalSettings", string.Join(";", parts) + ";", RegistryValueKind.String) };
            },
        },

        // ------------------------------------------------------------ Планировщик
        new RegistryTweak
        {
            Id = "mmcss", Category = CatScheduler, Impact = TweakImpact.Medium,
            Title = "Приоритет игр в планировщике мультимедиа",
            Description = "Служба MMCSS резервирует меньше процессорного времени для фона (SystemResponsiveness 10% вместо 20%), " +
                          "а задачи категории «Игры» получают высокий приоритет CPU и GPU. Снимается сетевое ограничение NetworkThrottling.",
            Values = new[]
            {
                RegValue.Lm(MmPath, "SystemResponsiveness", 10),
                RegValue.Lm(MmPath, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF)),
                RegValue.Lm(GamesTask, "GPU Priority", 8),
                RegValue.Lm(GamesTask, "Priority", 6),
                RegValue.Lm(GamesTask, "Scheduling Category", "High", RegistryValueKind.String),
                RegValue.Lm(GamesTask, "SFIO Priority", "High", RegistryValueKind.String),
            },
        },
        new RegistryTweak
        {
            Id = "win32prio", Category = CatScheduler, Impact = TweakImpact.Medium,
            Title = "Приоритет активного окна (кванты планировщика)",
            Description = "Короткие переменные кванты с тройным бустом для окна на переднем плане (Win32PrioritySeparation = 0x26). " +
                          "Игра получает больше процессорного времени, отклик ввода стабильнее.",
            Values = new[] { RegValue.Lm(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 0x26) },
        },

        // ------------------------------------------------------------ Фон
        new RegistryTweak
        {
            Id = "background_apps", Category = CatBackground, Impact = TweakImpact.Medium,
            Title = "Запретить фоновые UWP-приложения",
            Description = "Приложения из Microsoft Store (Почта, Погода, Xbox, Фотографии и т.д.) не будут работать в фоне и тратить CPU, память и диск.",
            Values = new[]
            {
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0),
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2),
            },
        },
        new ServiceTweak
        {
            Id = "telemetry", Category = CatBackground, Impact = TweakImpact.Low,
            Title = "Отключить телеметрию Windows",
            Description = "Отключает службы сбора диагностических данных (DiagTrack, dmwappushservice), которые периодически нагружают диск и процессор.",
            Services = new() { ["DiagTrack"] = 4, ["dmwappushservice"] = 4 },
        },
        new RegistryTweak
        {
            Id = "telemetry_policy", Category = CatBackground, Impact = TweakImpact.Low,
            Title = "Минимальный уровень диагностики и без рекламы",
            Description = "Минимальный объём телеметрии, отключены рекламный ID, «советы» и автоустановка рекламируемых приложений.",
            Values = new[]
            {
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SoftLandingEnabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338388Enabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-353694Enabled", 0),
            },
        },
        new RegistryTweak
        {
            Id = "widgets", Category = CatBackground, Impact = TweakImpact.Low,
            Title = "Отключить виджеты и «Новости и интересы»",
            Description = "Убирает фоновый процесс виджетов (Windows 11) и ленту новостей на панели задач (Windows 10), экономя память и трафик.",
            Values = new[]
            {
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0),
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0),
            },
        },
        new RegistryTweak
        {
            Id = "edge_bg", Category = CatBackground, Impact = TweakImpact.Low,
            Title = "Запретить Microsoft Edge работать в фоне",
            Description = "Edge не будет висеть в памяти после закрытия и предзагружаться при входе в систему (Startup Boost).",
            Values = new[]
            {
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0),
                RegValue.Lm(@"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0),
            },
        },
        new ServiceTweak
        {
            Id = "sysmain", Category = CatBackground, Impact = TweakImpact.Medium, Risk = TweakRisk.Moderate,
            Title = "Отключить SysMain (SuperFetch)",
            Description = "На SSD предзагрузка программ в память почти бесполезна, но периодически нагружает диск и CPU, вызывая статтеры. " +
                          "Не рекомендуется, если система стоит на HDD.",
            Services = new() { ["SysMain"] = 4 },
            RecommendedWhen = s => s.SystemDisk?.MediaType is "SSD" or "NVMe SSD",
            NotApplicable = s => s.SystemDisk?.MediaType == "HDD" ? "система на HDD — SysMain ускоряет запуск программ" : null,
        },
        new ServiceTweak
        {
            Id = "search_index", Category = CatBackground, Impact = TweakImpact.Medium, Risk = TweakRisk.Advanced,
            Title = "Отключить индексирование поиска",
            Description = "Служба Windows Search индексирует файлы в фоне и может нагружать диск во время игры. " +
                          "После отключения поиск файлов в меню «Пуск» и Проводнике станет медленнее.",
            Services = new() { ["WSearch"] = 4 },
            RecommendedWhen = _ => false,
        },

        // ------------------------------------------------------------ Интерфейс
        new RegistryTweak
        {
            Id = "visual_fx", Category = CatInterface, Impact = TweakImpact.Low, Risk = TweakRisk.Moderate,
            Title = "Облегчённые визуальные эффекты",
            Description = "Отключает анимации окон и панели задач, прозрачность и Aero Peek. Сглаживание шрифтов и миниатюры остаются. " +
                          "Немного освобождает GPU/CPU в фоне. Применится после повторного входа.",
            Values = new[]
            {
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3),
                RegValue.Cu(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", RegistryValueKind.String),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0),
                RegValue.Cu(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0),
                RegValue.Cu(@"Control Panel\Desktop", "MenuShowDelay", "0", RegistryValueKind.String),
            },
            AfterApply = Native.BroadcastSettingsChange,
        },
        new RegistryTweak
        {
            Id = "mouse_accel", Category = CatInterface, Impact = TweakImpact.Low, Risk = TweakRisk.Moderate,
            Title = "Отключить ускорение мыши",
            Description = "Убирает «Повышенную точность установки указателя»: движение мыши становится линейным — точнее прицеливание в шутерах. " +
                          "Ощущение мыши изменится.",
            Values = new[]
            {
                RegValue.Cu(@"Control Panel\Mouse", "MouseSpeed", "0", RegistryValueKind.String),
                RegValue.Cu(@"Control Panel\Mouse", "MouseThreshold1", "0", RegistryValueKind.String),
                RegValue.Cu(@"Control Panel\Mouse", "MouseThreshold2", "0", RegistryValueKind.String),
            },
            AfterApply = Native.ApplyMouseFromRegistry,
        },
        new RegistryTweak
        {
            Id = "sticky_keys", Category = CatInterface, Impact = TweakImpact.Low,
            Title = "Отключить залипание клавиш по Shift×5",
            Description = "Окно «Залипание клавиш» больше не будет выкидывать из игры при частом нажатии Shift.",
            Values = new[]
            {
                RegValue.Cu(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", RegistryValueKind.String),
                RegValue.Cu(@"Control Panel\Accessibility\ToggleKeys", "Flags", "58", RegistryValueKind.String),
                RegValue.Cu(@"Control Panel\Accessibility\Keyboard Response", "Flags", "122", RegistryValueKind.String),
            },
        },

        // ------------------------------------------------------------ Сеть
        new DynamicRegistryTweak
        {
            Id = "nagle", Category = CatNetwork, Impact = TweakImpact.Low, Risk = TweakRisk.Moderate,
            Title = "Отключить алгоритм Нейгла (пинг)",
            Description = "Пакеты отправляются сразу, без накопления. В части онлайн-игр (MMO, старые шутеры) снижает задержку на несколько мс.",
            Values = NagleValues,
        },

        // ------------------------------------------------------------ Накопители
        new RegistryTweak
        {
            Id = "ntfs_lastaccess", Category = CatStorage, Impact = TweakImpact.Low,
            Title = "Не обновлять время последнего доступа NTFS",
            Description = "Убирает лишнюю запись на диск при каждом чтении файла — полезно при загрузке игр с тысячами файлов.",
            Values = new[] { RegValue.Lm(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate", unchecked((int)0x80000001)) },
        },
        new CommandTweak
        {
            Id = "hibernate", Category = CatStorage, Impact = TweakImpact.Low, Risk = TweakRisk.Moderate,
            Title = "Отключить гибернацию",
            Description = "Освобождает на системном диске место, равное ~40–75% объёма ОЗУ (файл hiberfil.sys), и отключает «Быстрый запуск», " +
                          "который часто мешает корректной инициализации драйверов.",
            Check = () => Reg.Get(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") is int i && i == 0,
            DoApply = () => { Shell.Run(Shell.System32("powercfg.exe"), "/hibernate off"); return "гибернация отключена"; },
            DoRevert = () => Shell.Run(Shell.System32("powercfg.exe"), "/hibernate on"),
        },
        new ActionTweak
        {
            Id = "cleanup", Category = CatStorage, Impact = TweakImpact.Low,
            Title = "Очистить временные файлы",
            Description = "Удаляет содержимое папок TEMP пользователя и Windows, кэш эскизов и журналы отчётов об ошибках. Кэш шейдеров видеокарты НЕ трогаем, чтобы не было статтеров.",
            Run = Cleanup.Run,
        },
        new ActionTweak
        {
            Id = "dns_flush", Category = CatNetwork, Impact = TweakImpact.Low,
            Title = "Сбросить кэш DNS",
            Description = "Очищает кэш DNS — помогает при проблемах с подключением к игровым серверам.",
            Run = () => { Shell.Run(Shell.System32("ipconfig.exe"), "/flushdns"); return "кэш DNS очищен"; },
        },
    };

    private static IEnumerable<RegValue> NagleValues()
    {
        const string root = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        using var b = Reg.Base(RegistryHive.LocalMachine);
        using var k = b.OpenSubKey(root);
        if (k == null) yield break;
        foreach (var name in k.GetSubKeyNames())
        {
            using var iface = k.OpenSubKey(name);
            if (iface == null) continue;
            var dhcp = iface.GetValue("DhcpIPAddress")?.ToString();
            var ip = iface.GetValue("IPAddress") as string[];
            bool hasIp = (!string.IsNullOrEmpty(dhcp) && dhcp != "0.0.0.0") || (ip != null && ip.Any(a => !string.IsNullOrEmpty(a) && a != "0.0.0.0"));
            if (!hasIp) continue;
            yield return RegValue.Lm($@"{root}\{name}", "TcpAckFrequency", 1);
            yield return RegValue.Lm($@"{root}\{name}", "TCPNoDelay", 1);
        }
    }

    // ------------------------------------------------------------ Пресеты

    /// <summary>Рекомендуемый набор: безопасные твики с заметным эффектом.</summary>
    public static IEnumerable<Tweak> Recommended(SystemInfo s) => All.Where(t => t.IsRecommended(s));

    /// <summary>Максимальный набор: всё применимое, кроме пунктов «для опытных».</summary>
    public static IEnumerable<Tweak> Maximum(SystemInfo s) => All.Where(t => t.NotApplicableReason(s) == null && t.Risk != TweakRisk.Advanced);
}

internal static class Native
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, int[] vparam, uint winIni);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);

    private const uint SPI_SETMOUSE = 0x0004;
    private const uint SPIF_UPDATEINIFILE = 0x01, SPIF_SENDCHANGE = 0x02;

    public static void ApplyMouseFromRegistry()
    {
        try
        {
            int Read(string n) => int.TryParse(Reg.Get(RegistryHive.CurrentUser, @"Control Panel\Mouse", n)?.ToString(), out var v) ? v : 0;
            var vals = new[] { Read("MouseThreshold1"), Read("MouseThreshold2"), Read("MouseSpeed") };
            SystemParametersInfo(SPI_SETMOUSE, 0, vals, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
        }
        catch { /* ignore */ }
    }

    public static void BroadcastSettingsChange()
    {
        try { SendMessageTimeout((IntPtr)0xFFFF, 0x001A, UIntPtr.Zero, "WindowMetrics", 0x0002, 1000, out _); } catch { }
    }
}

public static class Cleanup
{
    public static string Run()
    {
        long freed = 0;
        var dirs = new List<string>
        {
            Path.GetTempPath(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportArchive"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows\WER\ReportQueue"),
        };
        foreach (var dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            freed += CleanDir(dir, false);

        // Кэш эскизов Проводника
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer");
        if (Directory.Exists(explorer))
        {
            foreach (var f in Directory.EnumerateFiles(explorer, "thumbcache_*.db"))
                freed += TryDelete(f);
        }
        return $"освобождено {freed / 1024.0 / 1024.0:0} МБ";
    }

    private static long CleanDir(string dir, bool removeSelf)
    {
        long freed = 0;
        if (!Directory.Exists(dir)) return 0;
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir))
                freed += TryDelete(f);
            foreach (var d in Directory.EnumerateDirectories(dir))
            {
                if (d.Contains("PCDoctor", StringComparison.OrdinalIgnoreCase)) continue;
                // Не уходим по ссылкам/точкам повторной обработки
                if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                freed += CleanDir(d, true);
            }
            if (removeSelf) Directory.Delete(dir, false);
        }
        catch { /* занято/нет доступа — пропускаем */ }
        return freed;
    }

    private static long TryDelete(string file)
    {
        try
        {
            var fi = new FileInfo(file);
            long len = fi.Length;
            if (fi.Name.StartsWith("pcdoctor", StringComparison.OrdinalIgnoreCase)) return 0;
            fi.Attributes = FileAttributes.Normal;
            fi.Delete();
            return len;
        }
        catch { return 0; }
    }
}
