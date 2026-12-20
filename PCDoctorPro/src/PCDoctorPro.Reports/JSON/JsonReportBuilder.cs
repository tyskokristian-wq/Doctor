using System.Text.Json;
using System.Text.Json.Serialization;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Reports.JSON;

public static class JsonReportBuilder
{
    public static async Task BuildAsync(DiagnosticSession session, string outputPath, ReportOptions options, CancellationToken ct)
    {
        var export = options.HideSerialNumbers ? Redact(session) : session;
        var json = JsonSerializer.Serialize(export, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        });
        await File.WriteAllTextAsync(outputPath, json, ct);
    }

    private static DiagnosticSession Redact(DiagnosticSession s)
    {
        const string redacted = "••••";
        var storage = s.Machine.Storage.Select(d => d with { SerialNumber = redacted }).ToList();
        var modules = s.Machine.Memory.Modules.Select(mm => mm with { SerialNumber = redacted }).ToList();
        var machine = s.Machine with
        {
            Storage = storage,
            Memory = s.Machine.Memory with { Modules = modules },
            Motherboard = s.Machine.Motherboard with { SerialNumber = redacted },
        };
        return s with { Machine = machine };
    }
}
