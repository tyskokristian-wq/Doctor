using Microsoft.Extensions.Logging;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Reports.Models;

namespace PCDoctorPro.Reports.PDF;

/// <summary>Professional PDF report with embedded DejaVu font (full Cyrillic support).</summary>
public static class PdfReportBuilder
{
    private sealed class EmbeddedFontResolver : IFontResolver
    {
        public string DefaultFontName => "DejaVu";
        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
            => new("DejaVu#" + (bold ? "b" : "") + (italic ? "i" : ""));
        public byte[]? GetFont(string faceName)
        {
            // Map to Windows-bundled DejaVu? Not bundled — fall back to Segoe UI files for Cyrillic.
            // We embed by reading the OS font file at runtime (report machine == Windows with fonts).
            var fileName = faceName switch
            {
                "DejaVu#b" => "segoeuib.ttf",
                "DejaVu#i" => "segoeuii.ttf",
                _ => "segoeui.ttf",
            };
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fileName);
            if (!File.Exists(path))
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts", fileName);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
    }

    static PdfReportBuilder()
    {
        try { GlobalFontSettings.FontResolver ??= new EmbeddedFontResolver(); } catch { /* Best-effort cleanup path: must never throw. */ }
    }

    public static Task BuildAsync(DiagnosticSession session, ReportKind kind, string outputPath,
        ReportOptions options, ILogger log, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var model = new ReportModel(session, options.HideSerialNumbers);
            using var doc = new PdfDocument();
            doc.Info.Title = $"PC Doctor Pro — Diagnostic Report ({session.Name})";
            doc.Info.Author = string.IsNullOrWhiteSpace(options.OrganizationName) ? "PC Doctor Pro" : options.OrganizationName;
            doc.Info.CreationDate = DateTime.Now;
            doc.Info.Keywords = "PC diagnostics, hardware report";

            var page = doc.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            var gfx = XGraphics.FromPdfPage(page);
            var font = new XFont("DejaVu", 10, XFontStyleEx.Regular);
            var fontBold = new XFont("DejaVu", 10, XFontStyleEx.Bold);
            var fontTitle = new XFont("DejaVu", 20, XFontStyleEx.Bold);
            var fontH1 = new XFont("DejaVu", 13, XFontStyleEx.Bold);
            var fontSmall = new XFont("DejaVu", 8, XFontStyleEx.Regular);
            var y = 50.0;
            const double left = 50, right = 545, lineH = 15;

            void NeedSpace(double h)
            {
                if (y + h > 790)
                {
                    page = doc.AddPage();
                    page.Size = PdfSharp.PageSize.A4;
                    gfx = XGraphics.FromPdfPage(page);
                    y = 50;
                }
            }
            void Title(string t) { NeedSpace(30); gfx.DrawString(t, fontTitle, XBrushes.DarkBlue, left, y); y += 26; }
            void H1(string t) { NeedSpace(24); y += 6; gfx.DrawString(t, fontH1, XBrushes.DarkBlue, left, y); y += 18; }
            void Row(string k, string v)
            {
                NeedSpace(lineH);
                gfx.DrawString(k, fontBold, XBrushes.Black, left, y);
                gfx.DrawString(Truncate(gfx, v, font, right - left - 180), font, XBrushes.Black, left + 180, y);
                y += lineH;
            }
            void Para(string t)
            {
                foreach (var line in Wrap(gfx, t, font, right - left))
                {
                    NeedSpace(lineH);
                    gfx.DrawString(line, font, XBrushes.Black, left, y);
                    y += lineH;
                }
            }

            // Header
            Title("PC Doctor Pro — Diagnostic Report");
            Row("Report No.", session.Id.ToString()[..8].ToUpperInvariant());
            Row("Date (UTC)", session.StartedAtUtc.ToString("yyyy-MM-dd HH:mm"));
            Row("Session", session.Name);
            Row("App version", session.AppVersion);
            Row("Computer", model.MachineTitle.Length > 0 ? model.MachineTitle : session.Machine.System.MachineName);
            Row("Windows", $"{session.Machine.System.OsName} {session.Machine.System.OsVersion}");

            if (kind == ReportKind.ServiceCenter)
            {
                H1("Service order");
                Row("Organization", options.OrganizationName ?? "—");
                Row("Technician", options.TechnicianName ?? "—");
                Row("Work order", options.WorkOrder ?? "—");
                Row("Client", options.ClientName ?? "—");
                Row("Device", options.DeviceModel ?? "—");
            }

            H1("Scores");
            var sc = session.Scores;
            Row("Overall", $"{ReportModel.ScoreText(sc?.Overall?.Value)} ({ReportModel.StateText(sc?.Overall?.State ?? OverallState.NoData)})");
            Row("Performance", ReportModel.ScoreText(sc?.Performance?.Value));
            Row("Cooling", ReportModel.ScoreText(sc?.Cooling?.Value));
            Row("Health", ReportModel.ScoreText(sc?.Health?.Value));
            Row("Stability", ReportModel.ScoreText(sc?.Stability?.Value));
            Row("Confidence", $"{(sc?.Confidence ?? 0):P0}");
            Row("Coverage", $"{(sc?.Coverage ?? 0):P0}");
            if (sc?.CriticalFlags.Count > 0)
            {
                NeedSpace(lineH);
                gfx.DrawString("CRITICAL FLAGS:", fontBold, XBrushes.Red, left, y); y += lineH;
                foreach (var f in sc.CriticalFlags) Para("• " + f);
            }

            H1("Hardware");
            Row("CPU", session.Machine.Cpu.Name);
            Row("Cores/Threads", $"{session.Machine.Cpu.PhysicalCores}/{session.Machine.Cpu.LogicalProcessors}");
            foreach (var g in session.Machine.Gpus)
                Row($"GPU {g.Index}", $"{g.Name} ({Formatting.Bytes(g.DedicatedMemoryBytes ?? 0)})");
            Row("RAM", $"{Formatting.Bytes(session.Machine.Memory.TotalBytes)} {session.Machine.Memory.Technology} {session.Machine.Memory.SpeedMtps} MT/s");
            foreach (var d in session.Machine.Storage)
                Row($"Drive {d.Index}", $"{d.Model} {Formatting.Bytes(d.SizeBytes)}");
            Row("Motherboard", $"{session.Machine.Motherboard.Manufacturer} {session.Machine.Motherboard.Product}");
            Row("BIOS", $"{session.Machine.Motherboard.BiosVendor} {session.Machine.Motherboard.BiosVersion}");
            if (session.Machine.Battery is { Present: true } b)
                Row("Battery", $"Health {b.HealthPercent:F1}%, wear {b.WearPercent:F1}%");

            if (kind is ReportKind.Detailed or ReportKind.Technical or ReportKind.ServiceCenter)
            {
                H1("Test results");
                foreach (var r in session.Results)
                {
                    NeedSpace(lineH * 2);
                    gfx.DrawString($"{r.Name} — {r.Status}", fontBold, XBrushes.Black, left, y); y += lineH;
                    Para($"  {r.SettingsSummary}; duration {(r.Duration?.ToString(@"mm\:ss") ?? "—")}" + (r.ErrorMessage is null ? "" : $"; {r.ErrorMessage}"));
                    if (r is GpuTestResult g)
                        Para($"  FPS avg {g.AvgFps:F1}, 1% low {g.P1LowFps:F1}, frames {g.FramesRendered}");
                    if (r is CpuTestResult c)
                        Para($"  {c.ScoreOpsPerSecond / 1e6:F1} Mops/s, stability {c.StabilityPct:F1}%, warm-up loss {c.WarmupLossPct:F1}%");
                    if (r is MemoryTestResult m)
                        Para($"  Read {m.ReadMBps:F0} MB/s, write {m.WriteMBps:F0} MB/s, errors {m.Errors}");
                    if (r is StorageTestResult s)
                        Para($"  SeqR {s.SeqReadMBps:F0} / SeqW {s.SeqWriteMBps:F0} MB/s");
                    if (r is CoolingTestResult cl)
                        Para($"  Idle {cl.IdleTempC:F1}C, load {cl.LoadTempC:F1}C, max {cl.MaxTempC:F1}C, headroom {cl.HeadroomC:F1}C");
                }
            }

            H1("Findings & recommendations");
            if (session.Recommendations.Count == 0) Para("No issues detected by the current rule set.");
            foreach (var rec in session.Recommendations.Take(kind == ReportKind.Summary ? 10 : 100))
            {
                NeedSpace(lineH * 2);
                gfx.DrawString($"[{ReportModel.SeverityText(rec.Severity)}] {rec.Title}", fontBold,
                    rec.Severity >= Severity.Error ? XBrushes.Red : XBrushes.Black, left, y); y += lineH;
                Para($"Observed: {rec.ObservedValue}. {rec.Description}");
                if (rec.Actions.Count > 0) Para("Actions: " + string.Join("; ", rec.Actions));
            }

            if (kind == ReportKind.ServiceCenter)
            {
                H1("Technician conclusion");
                Para(options.TechnicianComment ?? "—");
                Para("Verdict: " + (options.TechnicianVerdict ?? "—"));
            }

            H1("Limitations");
            Para("Software diagnostics cannot replace physical measurements (multimeter, oscilloscope, load tester). " +
                 "Temperatures depend on ambient conditions. Memory tests cover only the allocated region. " +
                 "Scores are heuristic estimates with stated confidence and coverage, not certifications.");

            // Footer on all pages.
            for (var i = 0; i < doc.PageCount; i++)
            {
                var g = XGraphics.FromPdfPage(doc.Pages[i]);
                g.DrawString($"PC Doctor Pro {session.AppVersion} • Page {i + 1}/{doc.PageCount} • Serials {(options.HideSerialNumbers ? "hidden" : "shown")}",
                    fontSmall, XBrushes.Gray, left, 820);
            }

            doc.Save(outputPath);
            log.LogInformation("PDF report saved: {Path}", outputPath);
        }, ct);
    }

    private static IEnumerable<string> Wrap(XGraphics gfx, string text, XFont font, double maxWidth)
    {
        var words = text.Split(' ');
        var line = "";
        foreach (var w in words)
        {
            var test = string.IsNullOrEmpty(line) ? w : line + " " + w;
            if (gfx.MeasureString(test, font).Width > maxWidth && line.Length > 0)
            {
                yield return line;
                line = w;
            }
            else line = test;
        }
        if (line.Length > 0) yield return line;
    }

    private static string Truncate(XGraphics gfx, string text, XFont font, double maxWidth)
    {
        if (gfx.MeasureString(text, font).Width <= maxWidth) return text;
        while (text.Length > 4 && gfx.MeasureString(text + "…", font).Width > maxWidth)
            text = text[..^1];
        return text + "…";
    }
}
