using System.Text;
using System.Net;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Reports.Models;

namespace PCDoctorPro.Reports.HTML;

public static class HtmlReportBuilder
{
    public static async Task BuildAsync(DiagnosticSession session, ReportKind kind, string outputPath,
        ReportOptions options, CancellationToken ct)
    {
        var m = new ReportModel(session, options.HideSerialNumbers);
        var sb = new StringBuilder();
        sb.Append("""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>PC Doctor Pro — Diagnostic Report</title>
            <style>
            :root{--bg:#0B0F19;--card:#161D2D;--accent:#3B82F6;--text:#F8FAFC;--muted:#94A3B8;--ok:#22C55E;--warn:#F59E0B;--bad:#EF4444}
            body{font-family:'Segoe UI',system-ui,sans-serif;background:var(--bg);color:var(--text);margin:0;padding:24px}
            .wrap{max-width:960px;margin:auto}.card{background:var(--card);border-radius:12px;padding:20px;margin:16px 0}
            h1{font-size:26px;margin:0}h2{font-size:18px;color:var(--accent);margin-top:0}
            table{width:100%;border-collapse:collapse}td,th{padding:6px 8px;border-bottom:1px solid #273449;text-align:left;font-size:14px}
            .muted{color:var(--muted)}.sev-Critical,.sev-Error{color:var(--bad);font-weight:700}.sev-Warning{color:var(--warn);font-weight:700}.sev-Ok{color:var(--ok)}
            .score{font-size:20px;font-weight:700}
            </style></head><body><div class="wrap">
            """);
        void H(string t) => sb.Append($"<div class=\"card\"><h2>{WebUtility.HtmlEncode(t)}</h2>");
        void End() => sb.Append("</div>");
        string E(string? s) => WebUtility.HtmlEncode(s ?? "—");

        sb.Append($"<h1>PC Doctor Pro — Diagnostic Report</h1><p class=\"muted\">{E(session.Name)} • {session.StartedAtUtc:yyyy-MM-dd HH:mm} UTC • App {E(session.AppVersion)}</p>");

        H("Scores");
        var sc = session.Scores;
        sb.Append("<table>");
        void ScoreRow(string n, double? v) => sb.Append($"<tr><td>{n}</td><td class=\"score\">{ReportModel.ScoreText(v)}</td></tr>");
        ScoreRow("Overall", sc?.Overall?.Value);
        ScoreRow("Performance", sc?.Performance?.Value);
        ScoreRow("Cooling", sc?.Cooling?.Value);
        ScoreRow("Health", sc?.Health?.Value);
        ScoreRow("Stability", sc?.Stability?.Value);
        sb.Append($"<tr><td>Confidence / Coverage</td><td>{(sc?.Confidence ?? 0):P0} / {(sc?.Coverage ?? 0):P0}</td></tr></table>");
        End();

        H("Hardware");
        sb.Append("<table>");
        sb.Append($"<tr><td>CPU</td><td>{E(session.Machine.Cpu.Name)} ({session.Machine.Cpu.PhysicalCores}C/{session.Machine.Cpu.LogicalProcessors}T)</td></tr>");
        foreach (var g in session.Machine.Gpus)
            sb.Append($"<tr><td>GPU {g.Index}</td><td>{E(g.Name)} — {Formatting.Bytes(g.DedicatedMemoryBytes ?? 0)}</td></tr>");
        sb.Append($"<tr><td>RAM</td><td>{Formatting.Bytes(session.Machine.Memory.TotalBytes)} {session.Machine.Memory.Technology}</td></tr>");
        foreach (var d in session.Machine.Storage)
            sb.Append($"<tr><td>Drive {d.Index}</td><td>{E(d.Model)} — {Formatting.Bytes(d.SizeBytes)} (S/N {E(m.Serial(d.SerialNumber))})</td></tr>");
        sb.Append($"<tr><td>Motherboard</td><td>{E(session.Machine.Motherboard.Manufacturer)} {E(session.Machine.Motherboard.Product)}</td></tr>");
        sb.Append("</table>");
        End();

        if (kind != ReportKind.Summary)
        {
            H("Test results");
            sb.Append("<table><tr><th>Test</th><th>Status</th><th>Settings</th><th>Key metric</th></tr>");
            foreach (var r in session.Results)
            {
                var metric = r switch
                {
                    GpuTestResult g => $"avg {g.AvgFps:F1} FPS, 1% low {g.P1LowFps:F1}",
                    CpuTestResult c => $"{c.ScoreOpsPerSecond / 1e6:F1} Mops/s",
                    MemoryTestResult mm => $"R {mm.ReadMBps:F0} / W {mm.WriteMBps:F0} MB/s",
                    StorageTestResult s => $"R {s.SeqReadMBps:F0} / W {s.SeqWriteMBps:F0} MB/s",
                    CoolingTestResult cl => $"max {cl.MaxTempC:F1} °C, headroom {cl.HeadroomC:F1} °C",
                    _ => "",
                };
                sb.Append($"<tr><td>{E(r.Name)}</td><td>{r.Status}</td><td>{E(r.SettingsSummary)}</td><td>{E(metric)}</td></tr>");
            }
            sb.Append("</table>");
            End();
        }

        H("Findings & recommendations");
        if (session.Recommendations.Count == 0) sb.Append("<p>No issues detected.</p>");
        foreach (var rec in session.Recommendations)
        {
            sb.Append($"<p><span class=\"sev-{rec.Severity}\">[{rec.Severity}]</span> <b>{E(rec.Title)}</b><br>");
            sb.Append($"<span class=\"muted\">Observed: {E(rec.ObservedValue)}. Basis: {E(rec.Basis)}</span><br>{E(rec.Description)}");
            if (rec.Actions.Count > 0) sb.Append($"<br>Actions: {E(string.Join("; ", rec.Actions))}");
            sb.Append("</p>");
        }
        End();

        sb.Append("<p class=\"muted\">Software diagnostics cannot replace physical measurements. Scores are heuristic estimates with stated confidence and coverage.</p>");
        sb.Append("</div></body></html>");
        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, ct);
    }
}
