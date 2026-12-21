using System.Net;
using System.Text;
using PCDoctor.Core.Analysis;
using PCDoctor.Core.Hardware;
using PCDoctor.Core.Models;
using PCDoctor.Core.Services;

namespace PCDoctor.Core;

/// <summary>Отчёт в HTML (открывается в любом браузере, можно отправить другу или на форум).</summary>
public static class ReportBuilder
{
    public static string Build(TestSession s)
    {
        var sys = SystemInfo.Current;
        var sb = new StringBuilder();
        string E(string? v) => WebUtility.HtmlEncode(v ?? "");
        string Color(Grade g) => g switch
        {
            Grade.Excellent => "#3fb950", Grade.Good => "#7cc24a", Grade.Fair => "#d2a822", Grade.Poor => "#f0883e", Grade.Critical => "#f85149", _ => "#8b949e",
        };

        sb.Append("""
            <!DOCTYPE html><html lang="ru"><head><meta charset="utf-8"><title>PC Doctor — отчёт</title>
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <style>
            body{font-family:'Segoe UI',system-ui,sans-serif;background:#1c1c1c;color:#e6e6e6;margin:0;padding:32px;line-height:1.45}
            .wrap{max-width:1000px;margin:0 auto}
            h1{font-weight:600;margin:0 0 4px} h2{font-weight:600;margin:32px 0 12px;font-size:20px}
            .muted{color:#9da5ae} .card{background:#2b2b2b;border:1px solid #3a3a3a;border-radius:8px;padding:16px 20px;margin-bottom:12px}
            table{width:100%;border-collapse:collapse} td,th{padding:7px 8px;border-top:1px solid #3a3a3a;text-align:left}
            th{color:#9da5ae;font-weight:600;font-size:12px;text-transform:uppercase;border-top:none} td.num{text-align:right}
            .pill{display:inline-block;padding:2px 10px;border-radius:12px;color:#fff;font-size:12px;font-weight:600;margin-left:8px}
            .tip{background:#0a84ff1f;border-radius:6px;padding:6px 10px;margin:4px 0}
            .good{color:#3fb950}.bad{color:#f85149} .verdict{font-size:18px;font-weight:600}
            </style></head><body><div class="wrap">
            """);
        sb.Append($"<h1>PC Doctor — отчёт</h1><div class='muted'>{s.Started:dd.MM.yyyy HH:mm} · пресет: {E(s.Preset)}</div>");

        sb.Append("<h2>Система</h2><div class='card'><table>");
        void Row(string k, string v) => sb.Append($"<tr><td class='muted' style='width:200px'>{E(k)}</td><td>{E(v)}</td></tr>");
        Row("Процессор", $"{sys.CpuName} ({sys.CpuCores} ядер / {sys.CpuThreads} потоков)");
        Row("Видеокарта", $"{sys.GpuName} {(sys.GpuVramGb > 0 ? $"{sys.GpuVramGb:0.#} ГБ" : "")}, драйвер {sys.GpuDriverVersion}");
        Row("Память", $"{sys.RamTotalGb:0.#} ГБ, модулей {sys.RamModules.Count}, {sys.RamConfiguredSpeed} МГц (паспорт {sys.RamRatedSpeed})");
        Row("Материнская плата", sys.Motherboard);
        Row("Накопители", string.Join("; ", sys.Disks.Select(d => $"{d.Model} ({d.MediaType}, {d.SizeGb:0} ГБ)")));
        Row("ОС", $"{sys.OsName} {sys.OsDisplayVersion} (сборка {sys.OsBuild})");
        sb.Append("</table></div>");

        if (s.Before != null || s.After != null)
        {
            var verdict = Comparison.Verdict(s.Before, s.After);
            sb.Append("<h2>Игровой тест: до и после</h2>");
            if (verdict.Length > 0) sb.Append($"<div class='card verdict'>{E(verdict)}</div>");
            sb.Append("<div class='card'><table><tr><th>Показатель</th><th class='num'>До</th><th class='num'>После</th><th class='num'>Разница</th></tr>");
            foreach (var r in Comparison.Build(s.Before, s.After))
            {
                string cls = double.IsNaN(r.DeltaGood) || Math.Abs(r.DeltaGood) < 0.5 ? "" : r.DeltaGood > 0 ? "good" : "bad";
                sb.Append($"<tr><td>{E(r.Metric)}</td><td class='num'>{E(r.BeforeText)}</td><td class='num'><b>{E(r.AfterText)}</b></td><td class='num {cls}'><b>{E(r.DeltaText)}</b></td></tr>");
            }
            sb.Append("</table></div>");
        }

        if (s.Components.Count > 0)
        {
            sb.Append("<h2>Комплектующие</h2>");
            foreach (var c in s.Components)
            {
                sb.Append($"<div class='card'><div style='font-size:17px;font-weight:600'>{E(c.Name)}</div><div class='muted'>{E(c.Model)}</div>");
                foreach (var rating in new[] { c.Performance, c.Cooling }.Where(r => r != null))
                {
                    sb.Append($"<p><b>{E(rating!.Title)}</b><span class='pill' style='background:{Color(rating.Grade)}'>{E(rating.GradeName)} · {rating.Score}/100</span><br>{E(rating.Summary)}</p><ul>");
                    foreach (var d in rating.Details) sb.Append($"<li class='muted'>{E(d)}</li>");
                    sb.Append("</ul>");
                    foreach (var t in rating.Recommendations) sb.Append($"<div class='tip'>💡 {E(t)}</div>");
                }
                sb.Append("</div>");
            }
        }

        if (s.AppliedTweaks.Count > 0)
        {
            sb.Append("<h2>Применённые оптимизации</h2><div class='card'><ul>");
            foreach (var t in s.AppliedTweaks) sb.Append($"<li>{E(t)}</li>");
            sb.Append("</ul></div>");
        }
        sb.Append("<p class='muted'>Сформировано PC Doctor. Синтетический 3D-тест показывает относительное изменение производительности; прирост в конкретных играх может отличаться.</p>");
        sb.Append("</div></body></html>");
        return sb.ToString();
    }

    public static string Save(TestSession s)
    {
        var path = Path.Combine(AppPaths.ReportsDir, $"PCDoctor-report-{s.Id}.html");
        File.WriteAllText(path, Build(s), Encoding.UTF8);
        return path;
    }
}
