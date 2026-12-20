using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace PCDoctorPro.Infrastructure.Database;

internal static class Migrations
{
    private const int LatestVersion = 3;

    private static readonly string[] Scripts =
    [
        // v1: sessions table
        """
        CREATE TABLE IF NOT EXISTS sessions (
          id TEXT PRIMARY KEY,
          name TEXT NOT NULL,
          kind INTEGER NOT NULL,
          started_utc INTEGER NOT NULL,
          finished_utc INTEGER NULL,
          duration_s REAL NULL,
          status INTEGER NOT NULL,
          app_version TEXT NOT NULL DEFAULT '',
          scoring_version TEXT NOT NULL DEFAULT '',
          machine_json TEXT NOT NULL DEFAULT '{}',
          results_json TEXT NOT NULL DEFAULT '[]',
          scores_json TEXT NULL,
          recommendations_json TEXT NOT NULL DEFAULT '[]',
          alerts_json TEXT NOT NULL DEFAULT '[]',
          notes TEXT NOT NULL DEFAULT '',
          settings_json TEXT NOT NULL DEFAULT '{}',
          overall_score REAL NULL,
          critical_count INTEGER NOT NULL DEFAULT 0,
          warning_count INTEGER NOT NULL DEFAULT 0,
          machine_summary TEXT NOT NULL DEFAULT '',
          fingerprint TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS idx_sessions_started ON sessions(started_utc DESC);
        """,
        // v2: reference baselines
        """
        CREATE TABLE IF NOT EXISTS reference_results (
          id TEXT PRIMARY KEY,
          hardware_model TEXT NOT NULL,
          normalized_model TEXT NOT NULL,
          component INTEGER NOT NULL,
          test_kind INTEGER NOT NULL,
          algorithm_version TEXT NOT NULL,
          settings_hash TEXT NOT NULL,
          settings_summary TEXT NOT NULL DEFAULT '',
          value REAL NOT NULL,
          unit TEXT NOT NULL DEFAULT '',
          higher_is_better INTEGER NOT NULL DEFAULT 1,
          source TEXT NOT NULL DEFAULT '',
          sample_size INTEGER NULL,
          collected_utc INTEGER NULL,
          is_user_baseline INTEGER NOT NULL DEFAULT 1
        );
        CREATE INDEX IF NOT EXISTS idx_ref_lookup ON reference_results(component, normalized_model, test_kind, algorithm_version, settings_hash);
        """,
        // v3: sensor log (optional CSV-backed cache lives in files; table keeps rollups)
        """
        CREATE TABLE IF NOT EXISTS schema_version (version INTEGER PRIMARY KEY, applied_utc INTEGER NOT NULL);
        """,
    ];

    public static async Task MigrateAsync(SqliteConnection conn, ILogger log, CancellationToken ct)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS schema_version (version INTEGER PRIMARY KEY, applied_utc INTEGER NOT NULL)";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        int current = 0;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT MAX(version) FROM schema_version";
            var v = await cmd.ExecuteScalarAsync(ct);
            if (v is not null && v != DBNull.Value) current = Convert.ToInt32(v);
        }
        for (var v = current + 1; v <= LatestVersion && v <= Scripts.Length; v++)
        {
            log.LogInformation("Applying database migration v{Version}", v);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
            try
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = Scripts[v - 1];
                await cmd.ExecuteNonQueryAsync(ct);
                await using var ver = conn.CreateCommand();
                ver.Transaction = tx;
                ver.CommandText = "INSERT INTO schema_version (version, applied_utc) VALUES ($v, $t)";
                ver.Parameters.AddWithValue("$v", v);
                ver.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                await ver.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }
    }
}
