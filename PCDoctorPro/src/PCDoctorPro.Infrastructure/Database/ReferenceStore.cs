using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PCDoctorPro.Core.Enums;
using PCDoctorPro.Core.Helpers;
using PCDoctorPro.Core.Interfaces;
using PCDoctorPro.Core.Models;

namespace PCDoctorPro.Infrastructure.Database;

/// <summary>
/// Reference performance database. Ships EMPTY of fabricated values:
/// only user baselines and explicitly-sourced entries are stored.
/// </summary>
public sealed class SqliteReferenceDatabase : IReferenceDatabase
{
    private readonly string _connectionString;
    private readonly ILogger<SqliteReferenceDatabase> _log;

    public SqliteReferenceDatabase(ILogger<SqliteReferenceDatabase> log, string dbPath)
    {
        _log = log;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
    }

    public async Task<ReferenceResult?> FindAsync(ComponentType component, string model, TestKind kind,
        string algorithmVersion, string settingsHash, CancellationToken ct = default)
    {
        var normalized = Guard.NormalizeModel(model);
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await Migrations.MigrateAsync(conn, _log, ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, hardware_model, normalized_model, component, test_kind, algorithm_version,
                   settings_hash, settings_summary, value, unit, higher_is_better, source,
                   sample_size, collected_utc, is_user_baseline
            FROM reference_results
            WHERE component = $c AND normalized_model = $m AND test_kind = $k
              AND algorithm_version = $a AND settings_hash = $s
            ORDER BY is_user_baseline DESC, collected_utc DESC LIMIT 1
            """;
        cmd.Parameters.AddWithValue("$c", (int)component);
        cmd.Parameters.AddWithValue("$m", normalized);
        cmd.Parameters.AddWithValue("$k", (int)kind);
        cmd.Parameters.AddWithValue("$a", algorithmVersion);
        cmd.Parameters.AddWithValue("$s", settingsHash);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new ReferenceResult
        {
            Id = Guid.Parse(reader.GetString(0)),
            HardwareModel = reader.GetString(1),
            NormalizedModel = reader.GetString(2),
            Component = (ComponentType)reader.GetInt32(3),
            TestKind = (TestKind)reader.GetInt32(4),
            AlgorithmVersion = reader.GetString(5),
            SettingsHash = reader.GetString(6),
            SettingsSummary = reader.GetString(7),
            Value = reader.GetDouble(8),
            Unit = reader.GetString(9),
            HigherIsBetter = reader.GetInt32(10) != 0,
            Source = reader.GetString(11),
            SampleSize = reader.IsDBNull(12) ? null : reader.GetInt32(12),
            CollectedAtUtc = reader.IsDBNull(13) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(13)),
            IsUserBaseline = reader.GetInt32(14) != 0,
        };
    }

    public async Task SaveUserBaselineAsync(ReferenceResult reference, CancellationToken ct = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await Migrations.MigrateAsync(conn, _log, ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO reference_results (id, hardware_model, normalized_model, component, test_kind,
              algorithm_version, settings_hash, settings_summary, value, unit, higher_is_better,
              source, sample_size, collected_utc, is_user_baseline)
            VALUES ($id,$hw,$norm,$c,$k,$a,$s,$ss,$v,$u,$h,$src,$n,$t,1)
            """;
        cmd.Parameters.AddWithValue("$id", reference.Id.ToString());
        cmd.Parameters.AddWithValue("$hw", reference.HardwareModel);
        cmd.Parameters.AddWithValue("$norm", string.IsNullOrEmpty(reference.NormalizedModel) ? Guard.NormalizeModel(reference.HardwareModel) : reference.NormalizedModel);
        cmd.Parameters.AddWithValue("$c", (int)reference.Component);
        cmd.Parameters.AddWithValue("$k", (int)reference.TestKind);
        cmd.Parameters.AddWithValue("$a", reference.AlgorithmVersion);
        cmd.Parameters.AddWithValue("$s", reference.SettingsHash);
        cmd.Parameters.AddWithValue("$ss", reference.SettingsSummary);
        cmd.Parameters.AddWithValue("$v", reference.Value);
        cmd.Parameters.AddWithValue("$u", reference.Unit);
        cmd.Parameters.AddWithValue("$h", reference.HigherIsBetter ? 1 : 0);
        cmd.Parameters.AddWithValue("$src", string.IsNullOrEmpty(reference.Source) ? "User baseline" : reference.Source);
        cmd.Parameters.AddWithValue("$n", reference.SampleSize ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$t", (reference.CollectedAtUtc ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ReferenceResult>> ListUserBaselinesAsync(CancellationToken ct = default)
    {
        var list = new List<ReferenceResult>();
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await Migrations.MigrateAsync(conn, _log, ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT hardware_model, test_kind, value, unit, collected_utc FROM reference_results WHERE is_user_baseline = 1 ORDER BY collected_utc DESC LIMIT 500";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ReferenceResult
            {
                HardwareModel = reader.GetString(0),
                TestKind = (TestKind)reader.GetInt32(1),
                Value = reader.GetDouble(2),
                Unit = reader.GetString(3),
                CollectedAtUtc = reader.IsDBNull(4) ? null : DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(4)),
                IsUserBaseline = true,
            });
        }
        return list;
    }
}
