using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Reports.CSV;
using PCDoctorPro.Reports.HTML;
using PCDoctorPro.Reports.JSON;
using PCDoctorPro.Reports.PDF;

namespace PCDoctorPro.Reports;

public sealed class ReportService : IReportService
{
    private readonly ILogger<ReportService> _log;

    public ReportService(ILogger<ReportService> log) => _log = log;

    public async Task<string> ExportAsync(DiagnosticSession session, ReportKind kind, ReportFormat format,
        string outputPath, ReportOptions options, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        _log.LogInformation("Exporting {Format} {Kind} report to {Path}", format, kind, outputPath);
        switch (format)
        {
            case ReportFormat.Pdf:
                await PdfReportBuilder.BuildAsync(session, kind, outputPath, options, _log, ct);
                break;
            case ReportFormat.Html:
                await HtmlReportBuilder.BuildAsync(session, kind, outputPath, options, ct);
                break;
            case ReportFormat.Json:
                await JsonReportBuilder.BuildAsync(session, outputPath, options, ct);
                break;
            case ReportFormat.Csv:
                await CsvReportBuilder.BuildAsync(session, outputPath, options, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
        return outputPath;
    }
}
