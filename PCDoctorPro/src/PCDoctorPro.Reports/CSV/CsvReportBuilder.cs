using System.Globalization;
using System.Text;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Reports.CSV;

public static class CsvReportBuilder
{
    public static async Task BuildAsync(DiagnosticSession session, string outputPath, ReportOptions options, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine("section,key,value");
        void Row(string section, string key, object? value)
            => sb.AppendLine($"{Q(section)},{Q(key)},{Q(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "")}");
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

        Row("session", "id", session.Id);
        Row("session", "name", session.Name);
        Row("session", "started_utc", session.StartedAtUtc.ToString("O"));
        Row("session", "status", session.Status);
        Row("scores", "overall", session.Scores?.Overall?.Value);
        Row("scores", "performance", session.Scores?.Performance?.Value);
        Row("scores", "cooling", session.Scores?.Cooling?.Value);
        Row("scores", "health", session.Scores?.Health?.Value);
        Row("scores", "stability", session.Scores?.Stability?.Value);
        Row("hardware", "cpu", session.Machine.Cpu.Name);
        foreach (var g in session.Machine.Gpus) Row("hardware", $"gpu{g.Index}", g.Name);
        Row("hardware", "ram_bytes", session.Machine.Memory.TotalBytes);
        foreach (var r in session.Results)
        {
            Row("result", r.Name + ".status", r.Status);
            if (r is CpuTestResult c) Row("result", r.Name + ".mops", c.ScoreOpsPerSecond / 1e6);
            if (r is GpuTestResult g) Row("result", r.Name + ".avg_fps", g.AvgFps);
            if (r is MemoryTestResult m) Row("result", r.Name + ".read_mbps", m.ReadMBps);
        }
        foreach (var rec in session.Recommendations)
            Row("recommendation", rec.Severity + "." + rec.Title, rec.ObservedValue);
        await File.WriteAllTextAsync(outputPath, sb.ToString(), Encoding.UTF8, ct);
    }
}
