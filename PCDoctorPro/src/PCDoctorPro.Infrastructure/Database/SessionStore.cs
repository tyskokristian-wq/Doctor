using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;
using PCDoctorPro.Infrastructure.Storage;

namespace PCDoctorPro.Infrastructure.Database;

/// <summary>SQLite-backed diagnostic history with versioned migrations.</summary>
public sealed class SqliteSessionStore : IDiagnosticSessionStore
{
    private readonly string _connectionString;
    private readonly ILogger<SqliteSessionStore> _log;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public SqliteSessionStore(ILogger<SqliteSessionStore> log, string? dbPath = null)
    {
        _log = log;
        var path = dbPath ?? AppPaths.DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await Migrations.MigrateAsync(conn, _log, ct);
    }

    public async Task<Guid> SaveAsync(DiagnosticSession session, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var machineJson = JsonSerializer.Serialize(session.Machine, JsonOptions);
        var resultsJson = JsonSerializer.Serialize(session.Results.Select(SerializeResult).ToList(), JsonOptions);
        var scoresJson = session.Scores is null ? null : JsonSerializer.Serialize(session.Scores, JsonOptions);
        var recsJson = JsonSerializer.Serialize(session.Recommendations, JsonOptions);
        var alertsJson = JsonSerializer.Serialize(session.Alerts, JsonOptions);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO sessions (id, name, kind, started_utc, finished_utc, duration_s, status,
              app_version, scoring_version, machine_json, results_json, scores_json,
              recommendations_json, alerts_json, notes, settings_json, overall_score,
              critical_count, warning_count, machine_summary, fingerprint)
            VALUES ($id,$name,$kind,$started,$finished,$duration,$status,$app,$scoring,
              $machine,$results,$scores,$recs,$alerts,$notes,$settings,$overall,$crit,$warn,$summary,$fp)
            ON CONFLICT(id) DO UPDATE SET
              name=excluded.name, finished_utc=excluded.finished_utc, duration_s=excluded.duration_s,
              status=excluded.status, results_json=excluded.results_json, scores_json=excluded.scores_json,
              recommendations_json=excluded.recommendations_json, alerts_json=excluded.alerts_json,
              notes=excluded.notes, overall_score=excluded.overall_score,
              critical_count=excluded.critical_count, warning_count=excluded.warning_count;
            """;
        cmd.Parameters.AddWithValue("$id", session.Id.ToString());
        cmd.Parameters.AddWithValue("$name", session.Name);
        cmd.Parameters.AddWithValue("$kind", (int)session.SessionKind);
        cmd.Parameters.AddWithValue("$started", session.StartedAtUtc.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$finished", session.FinishedAtUtc?.ToUnixTimeSeconds() ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$duration", session.Duration?.TotalSeconds ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$status", (int)session.Status);
        cmd.Parameters.AddWithValue("$app", session.AppVersion);
        cmd.Parameters.AddWithValue("$scoring", session.ScoringVersion);
        cmd.Parameters.AddWithValue("$machine", machineJson);
        cmd.Parameters.AddWithValue("$results", resultsJson);
        cmd.Parameters.AddWithValue("$scores", scoresJson ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$recs", recsJson);
        cmd.Parameters.AddWithValue("$alerts", alertsJson);
        cmd.Parameters.AddWithValue("$notes", session.Notes);
        cmd.Parameters.AddWithValue("$settings", session.SettingsJson);
        cmd.Parameters.AddWithValue("$overall", session.Scores?.Overall?.Value ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$crit", session.Alerts.Count(a => a.Severity == Severity.Critical));
        cmd.Parameters.AddWithValue("$warn", session.Alerts.Count(a => a.Severity == Severity.Warning));
        cmd.Parameters.AddWithValue("$summary", MachineSummary(session.Machine));
        cmd.Parameters.AddWithValue("$fp", session.Machine.HardwareFingerprint);
        await cmd.ExecuteNonQueryAsync(ct);
        return session.Id;
    }

    public async Task<DiagnosticSession?> LoadAsync(Guid id, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM sessions WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return ReadSession(reader);
    }

    public async Task<IReadOnlyList<DiagnosticSessionHeader>> ListAsync(SessionQuery query, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        var list = new List<DiagnosticSessionHeader>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, name, kind, started_utc, duration_s, status, overall_score,
                   critical_count, warning_count, machine_summary
            FROM sessions WHERE ($from IS NULL OR started_utc >= $from)
              AND ($to IS NULL OR started_utc <= $to)
              AND ($kind IS NULL OR kind = $kind)
              AND ($search IS NULL OR name LIKE $like OR machine_summary LIKE $like)
            ORDER BY started_utc DESC LIMIT $limit OFFSET $offset
            """;
        cmd.Parameters.AddWithValue("$from", query.FromUtc?.ToUnixTimeSeconds() ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$to", query.ToUtc?.ToUnixTimeSeconds() ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$kind", query.Kind.HasValue ? (int)query.Kind.Value : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$search", string.IsNullOrWhiteSpace(query.SearchText) ? DBNull.Value : query.SearchText);
        cmd.Parameters.AddWithValue("$like", $"%{query.SearchText}%");
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(query.Limit, 1, 1000));
        cmd.Parameters.AddWithValue("$offset", Math.Max(0, query.Offset));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new DiagnosticSessionHeader
            {
                Id = Guid.Parse(reader.GetString(0)),
                Name = reader.GetString(1),
                SessionKind = (TestKind)reader.GetInt32(2),
                StartedAtUtc = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(3)),
                Duration = reader.IsDBNull(4) ? null : TimeSpan.FromSeconds(reader.GetDouble(4)),
                Status = (TestStatus)reader.GetInt32(5),
                OverallScore = reader.IsDBNull(6) ? null : reader.GetDouble(6),
                CriticalCount = reader.GetInt32(7),
                WarningCount = reader.GetInt32(8),
                MachineSummary = reader.GetString(9),
            });
        }
        return list;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM sessions WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<int> DeleteAllAsync(CancellationToken ct = default)
    {
        await InitializeAsync(ct);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM sessions";
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<long> GetDatabaseBytesAsync(CancellationToken ct = default)
    {
        try
        {
            var builder = new SqliteConnectionStringBuilder(_connectionString);
            var path = builder.DataSource;
            return Task.FromResult(File.Exists(path) ? new FileInfo(path).Length : 0);
        }
        catch { return Task.FromResult(0L); }
    }

    private static string MachineSummary(MachineSnapshot m)
        => $"{m.Cpu.Name} / {(m.Gpus.Count > 0 ? m.Gpus[0].Name : "no GPU")} / {m.Memory.TotalBytes / 1024 / 1024 / 1024} GB";

    private sealed record StoredResult(string Type, string Json);

    private static StoredResult SerializeResult(TestResultBase r)
        => new(r.GetType().Name, JsonSerializer.Serialize(r, r.GetType(), JsonOptions));

    private DiagnosticSession ReadSession(SqliteDataReader reader)
    {
        string? GetText(string name)
        {
            var i = reader.GetOrdinal(name);
            return reader.IsDBNull(i) ? null : reader.GetString(i);
        }
        var id = Guid.Parse(GetText("id")!);
        var machine = JsonSerializer.Deserialize<MachineSnapshot>(GetText("machine_json") ?? "{}", JsonOptions) ?? new MachineSnapshot();
        var stored = JsonSerializer.Deserialize<List<StoredResult>>(GetText("results_json") ?? "[]", JsonOptions) ?? new();
        var results = new List<TestResultBase>();
        foreach (var s in stored)
        {
            try
            {
                TestResultBase? r = s.Type switch
                {
                    nameof(CpuTestResult) => JsonSerializer.Deserialize<CpuTestResult>(s.Json, JsonOptions),
                    nameof(GpuTestResult) => JsonSerializer.Deserialize<GpuTestResult>(s.Json, JsonOptions),
                    nameof(MemoryTestResult) => JsonSerializer.Deserialize<MemoryTestResult>(s.Json, JsonOptions),
                    nameof(StorageTestResult) => JsonSerializer.Deserialize<StorageTestResult>(s.Json, JsonOptions),
                    nameof(CoolingTestResult) => JsonSerializer.Deserialize<CoolingTestResult>(s.Json, JsonOptions),
                    nameof(StressTestResult) => JsonSerializer.Deserialize<StressTestResult>(s.Json, JsonOptions),
                    _ => null,
                };
                if (r is not null) results.Add(r);
            }
            catch (Exception ex) { _log.LogWarning(ex, "Skipping unreadable stored result of type {Type}", s.Type); }
        }
        var scoresJson = GetText("scores_json");
        return new DiagnosticSession
        {
            Id = id,
            Name = GetText("name") ?? "",
            SessionKind = (TestKind)reader.GetInt32(reader.GetOrdinal("kind")),
            StartedAtUtc = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(reader.GetOrdinal("started_utc"))),
            FinishedAtUtc = reader.IsDBNull(reader.GetOrdinal("finished_utc")) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(reader.GetOrdinal("finished_utc"))),
            Duration = reader.IsDBNull(reader.GetOrdinal("duration_s")) ? null : TimeSpan.FromSeconds(reader.GetDouble(reader.GetOrdinal("duration_s"))),
            Status = (TestStatus)reader.GetInt32(reader.GetOrdinal("status")),
            AppVersion = GetText("app_version") ?? "",
            ScoringVersion = GetText("scoring_version") ?? "",
            Machine = machine,
            Results = results,
            Scores = scoresJson is null ? null : JsonSerializer.Deserialize<ScoreReport>(scoresJson, JsonOptions),
            Recommendations = JsonSerializer.Deserialize<List<Recommendation>>(GetText("recommendations_json") ?? "[]", JsonOptions) ?? new(),
            Alerts = JsonSerializer.Deserialize<List<AppAlert>>(GetText("alerts_json") ?? "[]", JsonOptions) ?? new(),
            Notes = GetText("notes") ?? "",
            SettingsJson = GetText("settings_json") ?? "",
        };
    }
}
