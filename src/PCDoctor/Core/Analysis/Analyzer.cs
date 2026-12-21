using PCDoctor.Core.Hardware;
using PCDoctor.Core.Models;

namespace PCDoctor.Core.Analysis;

public static class Thermals
{
    /// <summary>Сводка по записанным показаниям (первые skipSec секунд — прогрев, пропускаем для средних).</summary>
    public static ThermalSummary Summarize(IReadOnlyList<SensorSample> samples, double? cpuIdle = null, double? gpuIdle = null, double skipSec = 5)
    {
        var s = new ThermalSummary { Samples = samples.Count, CpuTempIdle = cpuIdle, GpuTempIdle = gpuIdle };
        if (samples.Count == 0) return s;
        var load = samples.Where(x => x.T >= skipSec).ToList();
        if (load.Count < 3) load = samples.ToList();

        s.CpuTempMax = Max(samples.Select(x => x.CpuTemp));
        s.CpuTempAvg = Avg(load.Select(x => x.CpuTemp));
        s.CpuClockAvg = Avg(load.Select(x => x.CpuClock), 0);
        s.CpuClockMin = Min(load.Select(x => x.CpuClock));
        s.CpuLoadAvg = Avg(load.Select(x => x.CpuLoad));
        s.CpuPowerAvg = Avg(load.Select(x => x.CpuPower));
        s.GpuTempMax = Max(samples.Select(x => x.GpuTemp));
        s.GpuTempAvg = Avg(load.Select(x => x.GpuTemp));
        s.GpuHotSpotMax = Max(samples.Select(x => x.GpuHotSpot));
        s.GpuClockAvg = Avg(load.Select(x => x.GpuClock), 0);
        s.GpuClockMin = Min(load.Select(x => x.GpuClock));
        s.GpuLoadAvg = Avg(load.Select(x => x.GpuLoad));
        s.GpuPowerAvg = Avg(load.Select(x => x.GpuPower));
        s.GpuFanAvg = Avg(load.Select(x => x.GpuFan));
        s.GpuFanMax = Max(samples.Select(x => x.GpuFan));
        // Троттлинг считаем, только если он держался заметную долю времени
        s.GpuThermalThrottle = load.Count(x => x.GpuThermalThrottle) >= Math.Max(2, load.Count / 10);
        s.GpuPowerThrottle = load.Count(x => x.GpuPowerThrottle) >= Math.Max(2, load.Count / 4);
        return s;
    }

    private static double? Avg(IEnumerable<double?> v, int digits = 1)
    {
        var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        return l.Count == 0 ? null : Math.Round(l.Average(), digits);
    }

    private static double? Max(IEnumerable<double?> v)
    {
        var l = v.Where(x => x.HasValue).Select(x => x!.Value).ToList();
        return l.Count == 0 ? null : l.Max();
    }

    private static double? Min(IEnumerable<double?> v)
    {
        var l = v.Where(x => x.HasValue && x.Value > 0).Select(x => x!.Value).ToList();
        return l.Count == 0 ? null : l.Min();
    }
}

/// <summary>Оценки охлаждения и работы комплектующих с рекомендациями.</summary>
public static class Raters
{
    /// <summary>Кусочно-линейная шкала: точки (температура → баллы).</summary>
    private static int ScaleTemp(double temp, (double t, double score)[] points)
    {
        if (temp <= points[0].t) return (int)points[0].score;
        for (int i = 1; i < points.Length; i++)
        {
            if (temp <= points[i].t)
            {
                var (t0, s0) = points[i - 1];
                var (t1, s1) = points[i];
                return (int)Math.Round(s0 + (s1 - s0) * (temp - t0) / (t1 - t0));
            }
        }
        return (int)points[^1].score;
    }

    public static Rating CpuCooling(ThermalSummary t, SystemInfo sys)
    {
        var r = new Rating { Title = "Охлаждение процессора" };
        if (t.CpuTempMax == null)
        {
            r.Grade = Grade.Unknown;
            r.Summary = "Датчик температуры процессора недоступен.";
            r.Recommendations.Add("Установите драйвер PawnIO (pawnio.eu) — он нужен для чтения датчиков CPU — и перезапустите программу.");
            return r;
        }
        double max = t.CpuTempMax.Value;
        int score = ScaleTemp(max, new[] { (55.0, 100.0), (65, 92), (72, 82), (80, 68), (88, 48), (95, 25), (100, 5) });

        // Троттлинг: частота под нагрузкой заметно ниже базовой
        bool throttle = false;
        if (t.CpuClockAvg is > 0 && sys.CpuBaseMhz > 0)
        {
            double ratio = t.CpuClockAvg.Value / sys.CpuBaseMhz;
            r.Details.Add($"Средняя частота под нагрузкой: {t.CpuClockAvg:0} МГц (базовая {sys.CpuBaseMhz} МГц)");
            if (ratio < 0.93 && max >= 90)
            {
                throttle = true;
                score -= 20;
                r.Details.Add("Обнаружен тепловой троттлинг — процессор сбрасывает частоту из-за перегрева.");
            }
            else if (ratio < 0.93)
            {
                r.Details.Add("Частота ниже базовой при нормальной температуре — вероятно, ограничение питания (план питания/BIOS).");
            }
        }
        if (t.CpuTempIdle is > 0)
        {
            double delta = max - t.CpuTempIdle.Value;
            r.Details.Add($"Простой: {t.CpuTempIdle:0} °C → нагрузка: макс. {max:0} °C, сред. {t.CpuTempAvg:0} °C (Δ {delta:0} °C)");
            if (t.CpuTempIdle > 50)
            {
                score -= 8;
                r.Details.Add("Высокая температура в простое — признак плохого контакта кулера или пыли.");
            }
        }
        else
        {
            r.Details.Add($"Под нагрузкой: макс. {max:0} °C, сред. {t.CpuTempAvg:0} °C");
        }
        if (t.CpuPowerAvg is > 0) r.Details.Add($"Потребление пакета CPU: {t.CpuPowerAvg:0.#} Вт");

        score = Math.Clamp(score, 0, 100);
        r.Score = score;
        r.Grade = Rating.FromScore(score);
        r.Summary = max switch
        {
            < 65 => "Процессор охлаждается с большим запасом.",
            < 75 => "Температуры в норме, запас есть.",
            < 85 => "Охлаждение справляется, но запас небольшой.",
            < 95 => "Процессор горячий: охлаждение на пределе.",
            _ => "Перегрев! Процессор работает у предельной температуры.",
        };

        bool boxCooler = sys.CpuName.Contains("i5-7500", StringComparison.OrdinalIgnoreCase) ||
                         sys.CpuName.Contains("i3-", StringComparison.OrdinalIgnoreCase);
        if (max >= 80 || throttle)
        {
            r.Recommendations.Add("Почистите радиатор и вентиляторы от пыли (сжатый воздух/кисточка).");
            r.Recommendations.Add("Замените термопасту на процессоре (Arctic MX-4/MX-6, Thermal Grizzly Kryonaut и т.п.).");
            if (boxCooler)
                r.Recommendations.Add("Боксовый кулер Intel слабый: башенный кулер на 4 теплотрубках (DeepCool AG400, ID-Cooling SE-224 и т.п.) снизит температуру на 15–25 °C.");
            r.Recommendations.Add("Проверьте, что вентилятор кулера подключён к CPU_FAN и в BIOS не стоит «тихий» профиль.");
        }
        else if (max >= 72)
        {
            r.Recommendations.Add("Раз в полгода чистите систему от пыли — сейчас запас по температуре небольшой.");
        }
        return r;
    }

    public static Rating GpuCooling(ThermalSummary t, SystemInfo sys)
    {
        var r = new Rating { Title = "Охлаждение видеокарты" };
        if (t.GpuTempMax == null)
        {
            r.Grade = Grade.Unknown;
            r.Summary = "Датчик температуры видеокарты недоступен.";
            r.Recommendations.Add("Обновите драйвер видеокарты.");
            return r;
        }
        double max = t.GpuTempMax.Value;
        int score = ScaleTemp(max, new[] { (60.0, 100.0), (68, 92), (75, 80), (80, 66), (84, 50), (88, 30), (93, 8) });
        r.Details.Add($"Под нагрузкой: макс. {max:0} °C, сред. {t.GpuTempAvg:0} °C" +
                      (t.GpuTempIdle is > 0 ? $" (простой {t.GpuTempIdle:0} °C)" : ""));
        if (t.GpuHotSpotMax is > 0)
        {
            r.Details.Add($"Горячая точка (Hot Spot): {t.GpuHotSpotMax:0} °C");
            if (t.GpuHotSpotMax - max > 20)
            {
                score -= 10;
                r.Details.Add("Большая разница Hot Spot и ядра — термопаста на GPU, вероятно, высохла.");
            }
        }
        if (t.GpuFanAvg is > 0)
        {
            r.Details.Add($"Вентиляторы: в среднем {t.GpuFanAvg:0}%, максимум {t.GpuFanMax:0}%");
            if (t.GpuFanAvg > 80 && max > 75)
            {
                score -= 8;
                r.Details.Add("Вентиляторы работают почти на максимуме, а температура высокая — охлаждению тяжело.");
            }
        }
        if (t.GpuClockAvg is > 0)
            r.Details.Add($"Частота ядра под нагрузкой: {t.GpuClockAvg:0} МГц (минимум {t.GpuClockMin:0} МГц)");
        if (t.GpuThermalThrottle)
        {
            score -= 20;
            r.Details.Add("Драйвер NVIDIA сообщает о тепловом ограничении частот (thermal slowdown).");
        }
        if (t.GpuPowerThrottle)
            r.Details.Add("Частоты упираются в лимит мощности (power cap) — это нормально для видеокарт под полной нагрузкой.");

        score = Math.Clamp(score, 0, 100);
        r.Score = score;
        r.Grade = Rating.FromScore(score);
        r.Summary = max switch
        {
            < 68 => "Видеокарта охлаждается отлично.",
            < 76 => "Температуры видеокарты в норме.",
            < 83 => "Видеокарта тёплая, но в допустимых пределах.",
            < 88 => "Видеокарта горячая — частоты могут снижаться.",
            _ => "Перегрев видеокарты!",
        };

        if (max >= 80 || t.GpuThermalThrottle)
        {
            r.Recommendations.Add("Продуйте радиатор видеокарты от пыли.");
            r.Recommendations.Add("Улучшите продув корпуса: минимум 1 вентилятор на вдув спереди и 1 на выдув сзади.");
            r.Recommendations.Add("Настройте более агрессивную кривую вентиляторов (MSI Afterburner).");
            r.Recommendations.Add("Если карте больше 3–4 лет — замена термопасты и термопрокладок снизит температуру на 5–15 °C.");
            r.Recommendations.Add("Андервольтинг через MSI Afterburner (кривая частот/напряжения) снижает нагрев без потери FPS.");
        }
        return r;
    }

    public static Rating CpuPerformance(CpuBenchResult b, ThermalSummary? t, SystemInfo sys)
    {
        var r = new Rating { Title = "Работа процессора" };
        r.Details.Add($"Однопоточный результат: {b.SingleThreadScore:0} очков");
        r.Details.Add($"Многопоточный результат: {b.MultiThreadScore:0} очков ({b.Threads} потоков, масштабирование ×{b.Scaling:0.0})");
        int score = 85;
        double expectedScaling = Math.Max(1, sys.CpuCores) * 0.85;
        if (b.Scaling < expectedScaling * 0.75)
        {
            score -= 20;
            r.Details.Add("Многопоточность масштабируется хуже ожидаемого — фоновые процессы или ограничения питания.");
            r.Recommendations.Add("Закройте фоновые программы и включите план питания «Максимальная производительность» (раздел «Оптимизация»).");
        }
        if (t?.CpuClockAvg is > 0 && sys.CpuBaseMhz > 0)
        {
            double ratio = t.CpuClockAvg.Value / sys.CpuBaseMhz;
            if (ratio >= 1.02)
            {
                score += 10;
                r.Details.Add($"Турбобуст работает: {t.CpuClockAvg:0} МГц под нагрузкой.");
            }
            else if (ratio < 0.95)
            {
                score -= 20;
                r.Details.Add("Процессор не держит базовую частоту под нагрузкой.");
                r.Recommendations.Add("Проверьте в BIOS: Intel Turbo Boost = Enabled, лимиты мощности (PL1/PL2) не занижены.");
            }
        }
        if (sys.CpuThreads <= 4)
            r.Recommendations.Add($"{sys.CpuName.Trim()} — {sys.CpuCores} ядер/{sys.CpuThreads} потоков: в современных играх процессор часто ограничивает FPS. Закрывайте браузер и лаунчеры во время игры.");
        r.Score = Math.Clamp(score, 0, 100);
        r.Grade = Rating.FromScore(r.Score);
        r.Summary = r.Grade <= Grade.Good ? "Процессор работает штатно." : "Есть проблемы с производительностью процессора.";
        return r;
    }

    public static Rating GpuPerformance(ThermalSummary t, GpuBenchResult? bench, SystemInfo sys)
    {
        var r = new Rating { Title = "Работа видеокарты" };
        int score = 85;
        var nv = sys.Nvidia;
        if (bench != null && bench.Scenes.Count > 0)
            r.Details.Add($"3D-тест: {bench.AvgFps:0} FPS в среднем, 1% low {bench.AvgLow1:0} FPS ({bench.Width}×{bench.Height})");
        if (t.GpuLoadAvg is > 0)
            r.Details.Add($"Загрузка GPU под нагрузкой: {t.GpuLoadAvg:0}%");
        if (t.GpuClockAvg is > 0 && nv?.MaxGraphicsClock is > 0)
        {
            double ratio = t.GpuClockAvg.Value / nv.MaxGraphicsClock.Value;
            r.Details.Add($"Частота: {t.GpuClockAvg:0} из {nv.MaxGraphicsClock:0} МГц максимальных ({ratio:P0})");
            if (ratio < 0.8)
            {
                score -= 15;
                r.Recommendations.Add("Видеокарта работает на сниженных частотах — проверьте температуру и режим питания в панели NVIDIA.");
            }
            else score += 5;
        }
        if (nv?.PcieWidthMax is > 0 && nv.PcieWidthCurrent is > 0)
        {
            r.Details.Add($"Шина PCIe: x{nv.PcieWidthCurrent} (максимум x{nv.PcieWidthMax}), Gen {nv.PcieGenMax}");
            if (nv.PcieWidthCurrent < nv.PcieWidthMax)
            {
                score -= 25;
                r.Recommendations.Add($"Видеокарта работает на x{nv.PcieWidthCurrent} вместо x{nv.PcieWidthMax}: переустановите её в верхний слот PCIe x16 и проверьте, что она вставлена до щелчка.");
            }
        }
        if (nv?.PowerLimit is > 0 && nv.PowerDefaultLimit is > 0 && nv.PowerLimit < nv.PowerDefaultLimit * 0.95)
        {
            score -= 10;
            r.Recommendations.Add($"Лимит мощности снижен ({nv.PowerLimit:0} Вт из {nv.PowerDefaultLimit:0} Вт) — верните Power Limit на 100% в MSI Afterburner.");
        }
        if (sys.GpuDriverDate is { } date)
        {
            var age = (DateTime.Now - date).TotalDays;
            r.Details.Add($"Драйвер: {sys.GpuDriverVersion} от {date:dd.MM.yyyy}");
            if (age > 180 && sys.IsDiscreteGpu)
            {
                score -= 10;
                r.Recommendations.Add($"Драйверу видеокарты {age / 30:0} мес. — обновите его (nvidia.com/drivers или приложение NVIDIA): новые драйверы дают прирост в свежих играх.");
            }
        }
        r.Score = Math.Clamp(score, 0, 100);
        r.Grade = Rating.FromScore(r.Score);
        r.Summary = r.Grade <= Grade.Good ? "Видеокарта работает штатно." : "Есть проблемы, мешающие видеокарте работать в полную силу.";
        return r;
    }

    public static Rating MemoryPerformance(MemoryBenchResult m, SystemInfo sys)
    {
        var r = new Rating { Title = "Работа оперативной памяти" };
        int score = 90;
        r.Details.Add($"Объём: {sys.RamTotalGb:0.#} ГБ, модулей: {sys.RamModules.Count}");
        foreach (var mod in sys.RamModules)
            r.Details.Add($"• {mod.Slot}: {mod.CapacityGb:0.#} ГБ {mod.Manufacturer} {mod.PartNumber} — SPD {mod.RatedSpeed} МГц" +
                          (mod.XmpSpeed > mod.RatedSpeed ? $", XMP {mod.XmpSpeed} МГц (по маркировке)" : "") + $", работает {mod.ConfiguredSpeed} МГц");
        r.Details.Add($"Чтение {m.ReadGBs:0.0} ГБ/с · запись {m.WriteGBs:0.0} ГБ/с · копирование {m.CopyGBs:0.0} ГБ/с · задержка {m.LatencyNs:0} нс");
        if (m.TheoreticalGBs > 0)
        {
            double eff = m.ReadGBs / m.TheoreticalGBs;
            r.Details.Add($"Теоретический пик: {m.TheoreticalGBs:0.0} ГБ/с, достигнуто {eff:P0}");
        }

        if (sys.RamModules.Count == 1)
        {
            score -= 30;
            r.Recommendations.Add("Память работает в одноканальном режиме (1 модуль). Второй такой же модуль удвоит пропускную способность — в играх с CPU-ограничением это +10–25% FPS.");
        }
        int rated = sys.RamRatedSpeed, configured = sys.RamConfiguredSpeed;
        if (rated > 0 && configured > 0 && configured < rated)
        {
            score -= 15;
            string board = sys.MotherboardProduct.ToUpperInvariant();
            bool limitedChipset = board.Contains("H110") || board.Contains("B150") || board.Contains("H170") || board.Contains("H310");
            r.Recommendations.Add($"Память работает на {configured} МГц, а умеет {rated} МГц. Включите XMP (профиль памяти) в BIOS: обычно раздел «Ai Tweaker»/«M.I.T.»/«OC» → XMP/D.O.C.P. = Profile 1.");
            if (sys.CpuName.Contains("i5-7", StringComparison.OrdinalIgnoreCase) || sys.CpuName.Contains("i3-7", StringComparison.OrdinalIgnoreCase))
                r.Recommendations.Add(limitedChipset
                    ? $"Плата {sys.MotherboardProduct} (чипсет 100-й серии) может не дать поднять частоту выше 2133 МГц — тогда выигрыш даст только второй модуль памяти."
                    : "Процессоры Intel 7-го поколения официально поддерживают DDR4-2400 — на платах B250/H270/Z270 XMP 2400 МГц должен заработать.");
        }
        else if (configured is > 0 and <= 2133)
        {
            r.Recommendations.Add("Память работает на базовой частоте DDR4-2133. Если у модулей есть профиль XMP (например, 2400 МГц) — включите его в BIOS: это бесплатный прирост 3–8% FPS в играх, упирающихся в процессор.");
        }
        if (sys.RamTotalGb > 0 && sys.RamTotalGb < 12)
        {
            score -= 15;
            r.Recommendations.Add($"{sys.RamTotalGb:0} ГБ памяти мало для современных игр — рекомендуется 16 ГБ (2×8 ГБ).");
        }
        if (m.LatencyNs > 110)
        {
            score -= 5;
            r.Details.Add("Высокая задержка памяти.");
        }
        r.Score = Math.Clamp(score, 0, 100);
        r.Grade = Rating.FromScore(r.Score);
        r.Summary = r.Recommendations.Count == 0 ? "Память настроена правильно." : "Память можно настроить лучше.";
        return r;
    }

    public static Rating DiskPerformance(DiskBenchResult d, DiskInfo? info)
    {
        var r = new Rating { Title = $"Накопитель {d.Drive}" };
        string type = info?.MediaType ?? d.MediaType;
        double expectedSeq = type switch { "HDD" => 150, "SSD" => 450, "NVMe SSD" => 1500, _ => 400 };
        double expected4k = type switch { "HDD" => 0.5, "SSD" => 20, "NVMe SSD" => 35, _ => 10 };
        r.Details.Add($"{info?.Model} ({type}, {info?.BusType})");
        r.Details.Add($"Последовательно: чтение {d.SeqReadMBs:0} МБ/с, запись {d.SeqWriteMBs:0} МБ/с");
        r.Details.Add($"Случайное чтение 4K: {d.Random4KReadMBs:0.0} МБ/с ({d.Random4KIops:0} IOPS)");
        r.Details.Add($"Свободно: {d.FreePercent:0}%");
        if (d.Temperature is > 0) r.Details.Add($"Температура: {d.Temperature:0} °C");
        if (!string.IsNullOrEmpty(info?.Health)) r.Details.Add($"Состояние (SMART): {info!.Health}");

        double seqRatio = Math.Min(1.2, d.SeqReadMBs / expectedSeq);
        double rndRatio = Math.Min(1.2, d.Random4KReadMBs / expected4k);
        int score = (int)Math.Round(100 * (0.6 * Math.Min(1, seqRatio) + 0.4 * Math.Min(1, rndRatio)));
        if (type == "HDD" && info?.IsSystem == true)
        {
            score = Math.Min(score, 45);
            r.Recommendations.Add("Система стоит на жёстком диске (HDD). Перенос Windows и игр на SSD — самое заметное ускорение загрузок и уменьшение фризов.");
        }
        if (d.FreePercent < 10)
        {
            score -= 15;
            r.Recommendations.Add("На диске меньше 10% свободного места — освободите место: это замедляет SSD и мешает обновлениям игр.");
        }
        if (info?.Health is "Предупреждение" or "Неисправен")
        {
            score -= 40;
            r.Recommendations.Add("SMART сообщает о проблемах с накопителем — срочно сделайте резервную копию важных данных!");
        }
        if (d.Temperature > 60)
        {
            score -= 10;
            r.Recommendations.Add("Накопитель перегревается — обеспечьте обдув или поставьте радиатор (для NVMe).");
        }
        if (seqRatio < 0.6 && type != "Неизвестно")
            r.Recommendations.Add("Скорость заметно ниже типичной для такого накопителя: проверьте режим AHCI в BIOS и кабель SATA (порт SATA3 6 Гбит/с).");
        r.Score = Math.Clamp(score, 0, 100);
        r.Grade = Rating.FromScore(r.Score);
        r.Summary = r.Grade <= Grade.Good ? "Накопитель работает нормально." : "Накопитель ограничивает систему.";
        return r;
    }

    public static Rating DiskCooling(double? temp)
    {
        var r = new Rating { Title = "Температура накопителя" };
        if (temp == null) { r.Grade = Grade.Unknown; r.Summary = "Нет данных"; return r; }
        r.Score = ScaleTemp(temp.Value, new[] { (40.0, 100.0), (50, 85), (60, 60), (70, 30), (80, 5) });
        r.Grade = Rating.FromScore(r.Score);
        r.Summary = $"{temp:0} °C";
        return r;
    }
}
