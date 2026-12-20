using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Reports.Models;

/// <summary>Privacy-aware view over a session for report builders.</summary>
public sealed class ReportModel
{
    private readonly DiagnosticSession _session;
    private readonly bool _hideSerials;

    public ReportModel(DiagnosticSession session, bool hideSerials)
    {
        _session = session;
        _hideSerials = hideSerials;
    }

    public DiagnosticSession Session => _session;
    public string Serial(string? s) => _hideSerials ? Guard.MaskSerial(s) : (s ?? "—");
    public string MachineTitle => $"{_session.Machine.System.SystemManufacturer} {_session.Machine.System.SystemModel}".Trim();

    public static string SeverityText(Severity s) => s switch
    {
        Severity.Ok => "OK",
        Severity.Warning => "Warning",
        Severity.Error => "Error",
        Severity.Critical => "Critical",
        _ => "Info",
    };

    public static string ScoreText(double? v) => v.HasValue ? $"{v:F1}/100" : "No data";
    public static string StateText(OverallState s) => s switch
    {
        OverallState.Excellent => "Excellent",
        OverallState.Good => "Good",
        OverallState.Fair => "Fair",
        OverallState.NeedsAttention => "Needs attention",
        OverallState.Poor => "Poor",
        OverallState.Critical => "Critical",
        OverallState.NotTested => "Not tested",
        OverallState.InsufficientData => "Insufficient data",
        _ => s.ToString(),
    };
}
