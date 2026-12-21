namespace PCDoctor.Core.Analysis;

public enum Preset { Low = 0, Medium = 1, High = 2, Ultra = 3 }

/// <summary>
/// Игра в базе прогноза. Все цифры — ориентиры для эталонной системы:
/// GTX 1660 Super (GPU-индекс 100), 1080p, и Core i5-7500 + DDR4-2400 2 канала (CPU-индекс 100).
/// </summary>
public sealed class GameInfo
{
    public required string Name { get; init; }
    public string Genre { get; init; } = "";
    /// <summary>FPS, ограниченный видеокартой (эталон GTX 1660 Super, 1080p): низкие/средние/высокие/ультра.</summary>
    public required double[] GpuFps { get; init; }
    /// <summary>FPS, ограниченный процессором (эталон i5-7500, 2×DDR4-2400) на средних настройках.</summary>
    public required double CpuFps { get; init; }
    /// <summary>Нужно видеопамяти (ГБ) по пресетам при 1080p.</summary>
    public double[] VramGb { get; init; } = { 3, 4, 5, 6 };
    public int RamGb { get; init; } = 16;
    /// <summary>Ограничение FPS движком (0 — нет).</summary>
    public int FpsCap { get; init; }
    /// <summary>Игре нужно 6+ потоков: на 4-поточных CPU сильно проседают 1% low.</summary>
    public bool ThreadHungry { get; init; }
    /// <summary>Во сколько раз поднимает FPS апскейлер (FSR/XeSS «Качество»), если он есть.</summary>
    public double UpscaleBoost { get; init; } = 1.0;
    public string Note { get; init; } = "";
    /// <summary>Неофициальная/непроверенная сборка — прогноз очень приблизительный.</summary>
    public bool Unofficial { get; init; }
    public string Warning { get; init; } = "";
}

public sealed record HardwareEntry(string Key, string Name, double Index, double VramGb = 0, int Threads = 0);

public static class GameDatabase
{
    public static readonly IReadOnlyList<GameInfo> Games = new List<GameInfo>
    {
        new()
        {
            Name = "GTA 6 (неофициальный порт «Vodka»)", Genre = "Открытый мир",
            GpuFps = new double[] { 16, 13, 10, 8 }, CpuFps = 18,
            VramGb = new double[] { 6.5, 8, 10, 12 }, RamGb = 32, ThreadHungry = true, UpscaleBoost = 1.35, Unofficial = true,
            Note = "Рекомпиляция утёкшей Xbox-сборки, а не ПК-версия. Ориентиры — отчёты игроков: ~30–40 FPS на RTX 3070 + Ryzen 5 3600 в 1080p с DLSS; " +
                   "26–27 FPS на RTX 3070 Ti в 1080p без апскейла (другая сборка). Ранние сборки занимали до 46 ГБ ОЗУ. Консольная версия работает в 30 FPS.",
            Warning = "Официальной ПК-версии GTA 6 нет (по сообщениям, Rockstar целится в 2027 год, но это не подтверждено). " +
                      "Порты собраны из утечки: вылеты, артефакты, статтеры при компиляции шейдеров; Take-Two удаляет их по жалобам, " +
                      "а под видом «сборок GTA 6» распространяют вирусы. Прогноз очень приблизительный.",
        },
        new() { Name = "GTA V (Legacy)", Genre = "Открытый мир", GpuFps = new double[] { 150, 120, 90, 68 }, CpuFps = 85, VramGb = new double[] { 2, 3, 4, 5 }, RamGb = 8, ThreadHungry = true, Note = "На 4 потоках возможны фризы при быстрой езде по городу." },
        new() { Name = "GTA V Enhanced", Genre = "Открытый мир", GpuFps = new double[] { 125, 95, 72, 55 }, CpuFps = 75, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.3 },
        new() { Name = "Red Dead Redemption 2", Genre = "Открытый мир", GpuFps = new double[] { 80, 62, 48, 38 }, CpuFps = 52, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.3, Note = "Очень требовательна к потокам CPU: на 4/4 ощутимые просадки в городах." },
        new() { Name = "Cyberpunk 2077 (2.x)", Genre = "RPG", GpuFps = new double[] { 68, 55, 44, 36 }, CpuFps = 48, VramGb = new double[] { 4, 5, 6, 7 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.4 },
        new() { Name = "Counter-Strike 2", Genre = "Шутер", GpuFps = new double[] { 260, 210, 170, 135 }, CpuFps = 140, VramGb = new double[] { 2, 3, 3.5, 4 }, RamGb = 8 },
        new() { Name = "Dota 2", Genre = "MOBA", GpuFps = new double[] { 230, 180, 140, 115 }, CpuFps = 140, VramGb = new double[] { 2, 2, 3, 4 }, RamGb = 8 },
        new() { Name = "Valorant", Genre = "Шутер", GpuFps = new double[] { 420, 340, 270, 220 }, CpuFps = 230, VramGb = new double[] { 1, 2, 2, 3 }, RamGb = 8 },
        new() { Name = "Fortnite", Genre = "Королевская битва", GpuFps = new double[] { 170, 110, 75, 52 }, CpuFps = 100, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.35, Note = "«Низкие» — режим «Производительность»." },
        new() { Name = "PUBG: Battlegrounds", Genre = "Королевская битва", GpuFps = new double[] { 145, 115, 90, 70 }, CpuFps = 95, VramGb = new double[] { 2, 3, 4, 5 }, RamGb = 16, ThreadHungry = true },
        new() { Name = "Apex Legends", Genre = "Королевская битва", GpuFps = new double[] { 175, 140, 110, 90 }, CpuFps = 120, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 8 },
        new() { Name = "Call of Duty: Warzone", Genre = "Королевская битва", GpuFps = new double[] { 92, 76, 62, 52 }, CpuFps = 72, VramGb = new double[] { 4, 5, 6, 7 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.35 },
        new() { Name = "Battlefield 6", Genre = "Шутер", GpuFps = new double[] { 62, 50, 40, 32 }, CpuFps = 42, VramGb = new double[] { 4, 5, 6, 8 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.35, Note = "Процессор ниже минимальных требований: в больших сражениях сильные просадки." },
        new() { Name = "Battlefield 2042", Genre = "Шутер", GpuFps = new double[] { 88, 72, 60, 50 }, CpuFps = 52, VramGb = new double[] { 4, 5, 6, 7 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.3 },
        new() { Name = "Escape from Tarkov", Genre = "Шутер", GpuFps = new double[] { 90, 78, 66, 55 }, CpuFps = 55, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 32, ThreadHungry = true, Note = "Сильно зависит от частоты и объёма памяти (рекомендуется 32 ГБ)." },
        new() { Name = "Rust", Genre = "Выживание", GpuFps = new double[] { 95, 78, 62, 50 }, CpuFps = 60, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, ThreadHungry = true },
        new() { Name = "Minecraft Java (без шейдеров)", Genre = "Песочница", GpuFps = new double[] { 350, 300, 250, 200 }, CpuFps = 150, VramGb = new double[] { 1, 1, 2, 2 }, RamGb = 8, Note = "Сильно зависит от дальности прорисовки и модов; Sodium даёт ×2–3." },
        new() { Name = "Roblox", Genre = "Песочница", GpuFps = new double[] { 250, 200, 160, 120 }, CpuFps = 150, VramGb = new double[] { 1, 2, 2, 3 }, RamGb = 8 },
        new() { Name = "World of Tanks / Мир танков", Genre = "Онлайн", GpuFps = new double[] { 190, 145, 110, 85 }, CpuFps = 120, VramGb = new double[] { 2, 3, 4, 5 }, RamGb = 8 },
        new() { Name = "War Thunder", Genre = "Онлайн", GpuFps = new double[] { 210, 160, 120, 90 }, CpuFps = 130, VramGb = new double[] { 2, 3, 4, 5 }, RamGb = 8 },
        new() { Name = "The Witcher 3 (Next-Gen, DX12)", Genre = "RPG", GpuFps = new double[] { 88, 72, 57, 46 }, CpuFps = 68, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, UpscaleBoost = 1.3 },
        new() { Name = "Elden Ring", Genre = "RPG", GpuFps = new double[] { 95, 82, 70, 56 }, CpuFps = 78, FpsCap = 60, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, Note = "Движок ограничивает FPS до 60." },
        new() { Name = "Baldur's Gate 3", Genre = "RPG", GpuFps = new double[] { 92, 76, 62, 50 }, CpuFps = 48, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.3, Note = "В 3-м акте (город) упор в процессор." },
        new() { Name = "Forza Horizon 5", Genre = "Гонки", GpuFps = new double[] { 115, 92, 76, 58 }, CpuFps = 90, VramGb = new double[] { 3, 4, 5, 6 }, RamGb = 16, UpscaleBoost = 1.25 },
        new() { Name = "Hogwarts Legacy", Genre = "RPG", GpuFps = new double[] { 62, 50, 40, 32 }, CpuFps = 48, VramGb = new double[] { 5, 6, 7, 8 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.35 },
        new() { Name = "Starfield", Genre = "RPG", GpuFps = new double[] { 38, 32, 26, 22 }, CpuFps = 33, VramGb = new double[] { 5, 6, 7, 8 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.35, Note = "Процессор ниже минимальных требований." },
        new() { Name = "Black Myth: Wukong", Genre = "Экшен", GpuFps = new double[] { 48, 40, 32, 25 }, CpuFps = 58, VramGb = new double[] { 5, 6, 7, 8 }, RamGb = 16, UpscaleBoost = 1.45 },
        new() { Name = "S.T.A.L.K.E.R. 2", Genre = "Шутер", GpuFps = new double[] { 32, 26, 21, 17 }, CpuFps = 30, VramGb = new double[] { 6, 7, 8, 9 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.45, Note = "Unreal Engine 5; процессор ниже минимальных требований." },
        new() { Name = "Monster Hunter Wilds", Genre = "Экшен", GpuFps = new double[] { 32, 26, 21, 16 }, CpuFps = 34, VramGb = new double[] { 6, 7, 8, 10 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.45, Note = "Минимальные требования рассчитаны на 1080p с апскейлом до 30 FPS." },
        new() { Name = "Assassin's Creed Shadows", Genre = "Экшен", GpuFps = new double[] { 31, 25, 20, 15 }, CpuFps = 35, VramGb = new double[] { 6, 8, 8, 10 }, RamGb = 16, ThreadHungry = true, UpscaleBoost = 1.4 },
        new() { Name = "Marvel Rivals", Genre = "Шутер", GpuFps = new double[] { 92, 72, 56, 42 }, CpuFps = 80, VramGb = new double[] { 4, 5, 6, 7 }, RamGb = 16, UpscaleBoost = 1.35 },
        new() { Name = "Helldivers 2", Genre = "Шутер", GpuFps = new double[] { 72, 58, 48, 40 }, CpuFps = 50, VramGb = new double[] { 4, 5, 6, 7 }, RamGb = 16, ThreadHungry = true },
        new() { Name = "Atomic Heart", Genre = "Шутер", GpuFps = new double[] { 105, 86, 70, 58 }, CpuFps = 90, VramGb = new double[] { 4, 5, 6, 7 }, RamGb = 16, UpscaleBoost = 1.3 },
        new() { Name = "Genshin Impact", Genre = "RPG", GpuFps = new double[] { 140, 120, 100, 85 }, CpuFps = 110, FpsCap = 60, VramGb = new double[] { 2, 3, 4, 5 }, RamGb = 8, Note = "По умолчанию ограничение 60 FPS." },
    };

    /// <summary>Относительная производительность видеокарт в 1080p (GTX 1660 Super = 100).</summary>
    public static readonly IReadOnlyList<HardwareEntry> Gpus = new List<HardwareEntry>
    {
        new("gt 1030", "GeForce GT 1030", 25, 2), new("gtx 1050 ti", "GeForce GTX 1050 Ti", 45, 4), new("gtx 1050", "GeForce GTX 1050", 36, 2),
        new("gtx 1060 3gb", "GeForce GTX 1060 3GB", 70, 3), new("gtx 1060", "GeForce GTX 1060 6GB", 75, 6), new("gtx 1070 ti", "GeForce GTX 1070 Ti", 110, 8),
        new("gtx 1070", "GeForce GTX 1070", 98, 8), new("gtx 1080 ti", "GeForce GTX 1080 Ti", 158, 11), new("gtx 1080", "GeForce GTX 1080", 125, 8),
        new("gtx 1650 super", "GeForce GTX 1650 Super", 80, 4), new("gtx 1650", "GeForce GTX 1650", 60, 4), new("gtx 1660 super", "GeForce GTX 1660 Super", 100, 6),
        new("gtx 1660 ti", "GeForce GTX 1660 Ti", 102, 6), new("gtx 1660", "GeForce GTX 1660", 90, 6),
        new("rtx 2060 super", "GeForce RTX 2060 Super", 135, 8), new("rtx 2060", "GeForce RTX 2060", 115, 6), new("rtx 2070 super", "GeForce RTX 2070 Super", 160, 8),
        new("rtx 2070", "GeForce RTX 2070", 145, 8), new("rtx 2080 super", "GeForce RTX 2080 Super", 185, 8), new("rtx 2080 ti", "GeForce RTX 2080 Ti", 215, 11),
        new("rtx 2080", "GeForce RTX 2080", 175, 8), new("rtx 3050", "GeForce RTX 3050", 90, 8), new("rtx 3060 ti", "GeForce RTX 3060 Ti", 175, 8),
        new("rtx 3060", "GeForce RTX 3060", 135, 12), new("rtx 3070 ti", "GeForce RTX 3070 Ti", 210, 8), new("rtx 3070", "GeForce RTX 3070", 200, 8),
        new("rtx 3080 ti", "GeForce RTX 3080 Ti", 280, 12), new("rtx 3080", "GeForce RTX 3080", 260, 10), new("rtx 3090", "GeForce RTX 3090", 290, 24),
        new("rtx 4060 ti", "GeForce RTX 4060 Ti", 190, 8), new("rtx 4060", "GeForce RTX 4060", 160, 8), new("rtx 4070 ti super", "GeForce RTX 4070 Ti Super", 335, 16),
        new("rtx 4070 ti", "GeForce RTX 4070 Ti", 310, 12), new("rtx 4070 super", "GeForce RTX 4070 Super", 285, 12), new("rtx 4070", "GeForce RTX 4070", 245, 12),
        new("rtx 4080", "GeForce RTX 4080", 375, 16), new("rtx 4090", "GeForce RTX 4090", 460, 24),
        new("rtx 5060 ti", "GeForce RTX 5060 Ti", 215, 16), new("rtx 5060", "GeForce RTX 5060", 185, 8), new("rtx 5070 ti", "GeForce RTX 5070 Ti", 360, 16),
        new("rtx 5070", "GeForce RTX 5070", 290, 12), new("rtx 5080", "GeForce RTX 5080", 410, 16), new("rtx 5090", "GeForce RTX 5090", 560, 32),
        new("rx 570", "Radeon RX 570", 68, 8), new("rx 580", "Radeon RX 580", 76, 8), new("rx 590", "Radeon RX 590", 84, 8),
        new("rx 5500 xt", "Radeon RX 5500 XT", 78, 8), new("rx 5600 xt", "Radeon RX 5600 XT", 112, 6), new("rx 5700 xt", "Radeon RX 5700 XT", 140, 8),
        new("rx 5700", "Radeon RX 5700", 125, 8), new("rx 6500 xt", "Radeon RX 6500 XT", 60, 4), new("rx 6600 xt", "Radeon RX 6600 XT", 150, 8),
        new("rx 6650 xt", "Radeon RX 6650 XT", 158, 8), new("rx 6600", "Radeon RX 6600", 135, 8), new("rx 6700 xt", "Radeon RX 6700 XT", 185, 12),
        new("rx 6750 xt", "Radeon RX 6750 XT", 195, 12), new("rx 6800 xt", "Radeon RX 6800 XT", 265, 16), new("rx 6800", "Radeon RX 6800", 230, 16),
        new("rx 6900 xt", "Radeon RX 6900 XT", 285, 16), new("rx 7600 xt", "Radeon RX 7600 XT", 170, 16), new("rx 7600", "Radeon RX 7600", 165, 8),
        new("rx 7700 xt", "Radeon RX 7700 XT", 230, 12), new("rx 7800 xt", "Radeon RX 7800 XT", 270, 16), new("rx 7900 xtx", "Radeon RX 7900 XTX", 390, 24),
        new("rx 7900 xt", "Radeon RX 7900 XT", 340, 20), new("rx 9060 xt", "Radeon RX 9060 XT", 210, 16), new("rx 9070 xt", "Radeon RX 9070 XT", 340, 16),
        new("rx 9070", "Radeon RX 9070", 300, 16), new("arc a750", "Intel Arc A750", 140, 8), new("arc a770", "Intel Arc A770", 150, 16),
        new("arc b580", "Intel Arc B580", 175, 12), new("uhd graphics 630", "Intel UHD 630 (встроенная)", 10, 1), new("radeon 780m", "Radeon 780M (встроенная)", 50, 4),
        new("vega 8", "Radeon Vega 8 (встроенная)", 18, 2),
    };

    /// <summary>Относительная игровая производительность процессоров (Core i5-7500 = 100).</summary>
    public static readonly IReadOnlyList<HardwareEntry> Cpus = new List<HardwareEntry>
    {
        new("i3-7100", "Core i3-7100", 70, Threads: 4), new("i5-6500", "Core i5-6500", 92, Threads: 4), new("i5-6600k", "Core i5-6600K", 102, Threads: 4),
        new("i5-7400", "Core i5-7400", 95, Threads: 4), new("i5-7500", "Core i5-7500", 100, Threads: 4), new("i5-7600k", "Core i5-7600K", 110, Threads: 4),
        new("i5-7600", "Core i5-7600", 106, Threads: 4), new("i7-6700k", "Core i7-6700K", 125, Threads: 8), new("i7-7700k", "Core i7-7700K", 132, Threads: 8),
        new("i7-7700", "Core i7-7700", 125, Threads: 8), new("i3-10100", "Core i3-10100", 115, Threads: 8), new("i5-8400", "Core i5-8400", 125, Threads: 6),
        new("i5-9400", "Core i5-9400F", 128, Threads: 6), new("i7-8700k", "Core i7-8700K", 160, Threads: 12), new("i7-8700", "Core i7-8700", 150, Threads: 12),
        new("i7-9700k", "Core i7-9700K", 168, Threads: 8), new("i5-10400", "Core i5-10400", 145, Threads: 12), new("i5-11400", "Core i5-11400", 160, Threads: 12),
        new("i5-12400", "Core i5-12400", 195, Threads: 12), new("i5-13400", "Core i5-13400", 210, Threads: 16), new("i5-12600k", "Core i5-12600K", 225, Threads: 16),
        new("i5-13600k", "Core i5-13600K", 255, Threads: 20), new("i5-14600k", "Core i5-14600K", 262, Threads: 20), new("i7-12700", "Core i7-12700", 235, Threads: 20),
        new("i7-13700k", "Core i7-13700K", 280, Threads: 24), new("i7-14700k", "Core i7-14700K", 290, Threads: 28), new("i9-13900k", "Core i9-13900K", 300, Threads: 32),
        new("i9-14900k", "Core i9-14900K", 305, Threads: 32), new("ultra 7 265k", "Core Ultra 7 265K", 290, Threads: 20),
        new("ryzen 5 1600", "Ryzen 5 1600", 90, Threads: 12), new("ryzen 5 2600", "Ryzen 5 2600", 105, Threads: 12), new("ryzen 5 3600", "Ryzen 5 3600", 140, Threads: 12),
        new("ryzen 5 5500", "Ryzen 5 5500", 155, Threads: 12), new("ryzen 5 5600x", "Ryzen 5 5600X", 180, Threads: 12), new("ryzen 5 5600", "Ryzen 5 5600", 175, Threads: 12),
        new("ryzen 7 5700x3d", "Ryzen 7 5700X3D", 230, Threads: 16), new("ryzen 7 5800x3d", "Ryzen 7 5800X3D", 240, Threads: 16), new("ryzen 7 5700x", "Ryzen 7 5700X", 185, Threads: 16),
        new("ryzen 7 5800x", "Ryzen 7 5800X", 190, Threads: 16), new("ryzen 7 3700x", "Ryzen 7 3700X", 150, Threads: 16), new("ryzen 7 2700", "Ryzen 7 2700", 115, Threads: 16),
        new("ryzen 5 7600x", "Ryzen 5 7600X", 230, Threads: 12), new("ryzen 5 7600", "Ryzen 5 7600", 225, Threads: 12), new("ryzen 5 9600x", "Ryzen 5 9600X", 245, Threads: 12),
        new("ryzen 7 7700x", "Ryzen 7 7700X", 240, Threads: 16), new("ryzen 7 7800x3d", "Ryzen 7 7800X3D", 300, Threads: 16), new("ryzen 7 9800x3d", "Ryzen 7 9800X3D", 340, Threads: 16),
    };

    private static string Normalize(string s)
    {
        s = s.ToLowerInvariant();
        foreach (var junk in new[] { "(r)", "(tm)", "nvidia", "geforce", "amd", "intel", "-core", "core" })
            s = s.Replace(junk, " ");
        s = " " + string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
        return s.Replace(" radeon rx ", " rx ");
    }

    private static HardwareEntry? Match(IReadOnlyList<HardwareEntry> list, string name)
    {
        var n = Normalize(name);
        // Длинные ключи первыми: «rtx 3060 ti» раньше «rtx 3060»
        return list.OrderByDescending(e => e.Key.Length)
                   .FirstOrDefault(e => n.Contains(" " + e.Key + " ") || n.Contains(" " + e.Key + "-") || n.Contains(" " + e.Key + "f ")
                                        || n.Contains(" " + e.Key + "k "));
    }

    public static HardwareEntry? MatchGpu(string name) => Match(Gpus, name);

    public static HardwareEntry? MatchCpu(string name) => Match(Cpus, name);
}
