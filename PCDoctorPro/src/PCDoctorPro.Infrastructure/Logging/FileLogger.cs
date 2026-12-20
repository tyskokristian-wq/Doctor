using System.Text;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Infrastructure.Storage;

namespace PCDoctorPro.Infrastructure.Logging;

/// <summary>Rolling file logger: pcdoctorpro.log + dated archives, 10 MB cap each, 14 files max.</summary>
public sealed class RollingFileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly LogLevel _minLevel;
    private bool _disposed;

    public RollingFileLoggerProvider(string? directory = null, LogLevel minLevel = LogLevel.Information)
    {
        _directory = directory ?? AppPaths.LogDirectory;
        Directory.CreateDirectory(_directory);
        _minLevel = minLevel;
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(_directory, categoryName, _minLevel);
    public void Dispose() { _disposed = true; }

    private sealed class FileLogger : ILogger
    {
        private static readonly object WriteLock = new();
        private const long MaxBytes = 10 * 1024 * 1024;
        private const int MaxFiles = 14;
        private readonly string _directory;
        private readonly string _category;
        private readonly LogLevel _minLevel;

        public FileLogger(string directory, string category, LogLevel minLevel)
        {
            _directory = directory; _category = category; _minLevel = minLevel;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= _minLevel;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var sb = new StringBuilder();
            sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
            sb.Append(" [").Append(logLevel.ToString().ToUpperInvariant().PadRight(7)).Append("] ");
            sb.Append(_category).Append(": ").Append(formatter(state, exception));
            if (exception is not null) sb.Append(" <= ").Append(exception);
            lock (WriteLock)
            {
                try
                {
                    var path = Path.Combine(_directory, Core.Constants.AppConstants.LogFileName);
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        var archive = Path.Combine(_directory, $"pcdoctorpro-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                        File.Move(path, archive);
                        Cleanup();
                    }
                    File.AppendAllText(path, sb.ToString() + Environment.NewLine, Encoding.UTF8);
                }
                catch { /* Best-effort cleanup path: must never throw. */ }
            }
        }

        private void Cleanup()
        {
            try
            {
                var files = new DirectoryInfo(_directory).GetFiles("pcdoctorpro-*.log")
                    .OrderByDescending(f => f.CreationTimeUtc).Skip(MaxFiles - 1).ToList();
                foreach (var f in files) f.Delete();
            }
            catch { /* Best-effort cleanup path: must never throw. */ }
        }
    }
}

public static class LoggingExtensions
{
    public static ILoggingBuilder AddRollingFile(this ILoggingBuilder builder, string? directory = null, LogLevel minLevel = LogLevel.Information)
    {
        builder.AddProvider(new RollingFileLoggerProvider(directory, minLevel));
        return builder;
    }
}
