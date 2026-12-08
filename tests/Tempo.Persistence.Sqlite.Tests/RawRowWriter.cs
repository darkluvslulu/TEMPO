using Microsoft.Data.Sqlite;
using NodaTime;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>
/// Writes deliberately malformed rows so fault-isolation behaviour can be tested against the real schema.
/// Kept in the test project: production code has no path that can create an unvalidated row.
/// </summary>
internal static class RawRowWriter
{
    public static async Task<string> InsertEventAsync(
        SqliteConnectionFactory factory,
        Guid calendarId,
        int timingKind = 0,
        string? timeZoneId = "UTC",
        long? startMs = null,
        long? endMs = null,
        string? startDate = null,
        string? endDate = null,
        string? id = null,
        string title = "malformed",
        bool ignoreCheckConstraints = false)
    {
        var eventId = id ?? Guid.NewGuid().ToString();
        // Default to June 2026 so malformed rows fall inside the ranges the isolation tests query.
        var start = startMs ?? Instant.FromUtc(2026, 6, 10, 9, 0).ToUnixTimeMilliseconds();
        var end = endMs ?? Instant.FromUtc(2026, 6, 10, 10, 0).ToUnixTimeMilliseconds();
        await using var conn = await factory.OpenAsync();
        if (ignoreCheckConstraints)
        {
            // Simulates a database written before a constraint existed (or by another tool).
            await using var pragma = conn.CreateCommand();
            pragma.CommandText = "PRAGMA ignore_check_constraints = ON;";
            await pragma.ExecuteNonQueryAsync();
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO events (id, calendar_id, title, notes, location, timing_kind,
                                start_utc_ms, end_utc_ms, tz_id, start_date, end_date,
                                revision, created_ms, updated_ms)
            VALUES ($id, $cal, $title, NULL, NULL, $kind, $startMs, $endMs, $tz, $startDate, $endDate, 1, 0, 0)
            """;
        cmd.Parameters.AddWithValue("$id", eventId);
        cmd.Parameters.AddWithValue("$cal", calendarId.ToString());
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$kind", timingKind);
        cmd.Parameters.AddWithValue("$startMs", (object?)start ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$endMs", (object?)end ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tz", (object?)timeZoneId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$startDate", (object?)startDate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$endDate", (object?)endDate ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
        return eventId;
    }

    public static async Task ExecuteAsync(SqliteConnectionFactory factory, string sql)
    {
        await using var conn = await factory.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<long> ScalarAsync(SqliteConnectionFactory factory, string sql)
    {
        await using var conn = await factory.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
