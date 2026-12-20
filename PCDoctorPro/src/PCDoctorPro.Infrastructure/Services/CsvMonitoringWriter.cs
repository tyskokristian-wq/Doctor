using System.Globalization;
using System.Text;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Infrastructure.Services;

/// <summary>Appends monitoring snapshots to CSV for external analysis.</summary>
public sealed class CsvMonitoringWriter : IDisposable
{
    private StreamWriter? _writer;
    private bool _disposed;

    public bool IsRecording => _writer is not null;
    public string? FilePath { get; private set; }

    public void Start(string filePath, IReadOnlyList<SensorReading> sensors)
    {
        Stop();
        FilePath = filePath;
        _writer = new StreamWriter(filePath, append: false, Encoding.UTF8);
        _writer.Write("timestamp_utc");
        foreach (var s in sensors)
            _writer.Write($",\"{Escape(s.Descriptor.Component)}|{Escape(s.Descriptor.Name)}\"");
        _writer.WriteLine();
        _writer.Flush();
    }

    public void Append(DateTimeOffset timestamp, IReadOnlyList<SensorReading> sensors)
    {
        if (_writer is null) return;
        _writer.Write(timestamp.ToString("O", CultureInfo.InvariantCulture));
        foreach (var s in sensors)
            _writer.Write($",{(s.Value?.ToString("G", CultureInfo.InvariantCulture) ?? "")}");
        _writer.WriteLine();
    }

    public void Stop()
    {
        try { _writer?.Flush(); _writer?.Dispose(); } catch { /* Best-effort cleanup path: must never throw. */ }
        _writer = null;
    }

    private static string Escape(string s) => s.Replace("\"", "\"\"");

    public void Dispose() => Stop();
}
