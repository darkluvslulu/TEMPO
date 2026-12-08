using Microsoft.Data.Sqlite;
using NodaTime;
using NodaTime.Text;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite;

/// <summary>
/// SQLite-backed repository. Reads never let one bad row hide the rest: mapping happens per row through
/// <see cref="EventMapper"/> and a rejected row is reported through <see cref="QueryResult{T}.Rejected"/>
/// instead of aborting the query. Nothing here modifies, deletes or rewrites a rejected row.
/// </summary>
public sealed class SqliteCalendarRepository(SqliteConnectionFactory factory, Action<RecordRejection>? onRejected = null)
    : ICalendarRepository
{
    private static readonly LocalDatePattern DatePattern = LocalDatePattern.Iso;

    private const string EventColumns = "id, calendar_id, title, notes, location, timing_kind, start_utc_ms, end_utc_ms, tz_id, start_date, end_date, revision, created_ms, updated_ms, deleted_ms, reminder_minutes, color_hex";

    public async Task AddCalendarAsync(TempoCalendar calendar, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO calendars(id, name, color_hex, time_zone_id) VALUES ($id, $n, $c, $tz)";
        cmd.Parameters.AddWithValue("$id", calendar.Id.ToString());
        cmd.Parameters.AddWithValue("$n", calendar.Name);
        cmd.Parameters.AddWithValue("$c", calendar.ColorHex);
        cmd.Parameters.AddWithValue("$tz", calendar.TimeZoneId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<QueryResult<TempoCalendar>> GetCalendarsAsync(CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, color_hex, time_zone_id FROM calendars ORDER BY name";

        var items = new List<TempoCalendar>();
        var rejected = new List<RecordRejection>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            var rawId = ReadStringOrNull(r, 0);
            if (rawId is null || !Guid.TryParse(rawId, out var id) || id == Guid.Empty)
            {
                Rejected(rejected, "calendars", rawId, RecordRejectionReason.MalformedIdentifier,
                    $"calendar id '{rawId ?? "NULL"}' is not a GUID.");
                continue;
            }

            items.Add(new TempoCalendar(new CalendarId(id), r.GetString(1), r.GetString(2), r.GetString(3)));
        }

        return new QueryResult<TempoCalendar>(items, rejected);
    }

    public async Task UpsertEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        var row = EventMapper.ToRecord(calendarEvent);

        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO events (id, calendar_id, title, notes, location, timing_kind,
                                start_utc_ms, end_utc_ms, tz_id, start_date, end_date,
                                revision, created_ms, updated_ms, deleted_ms, reminder_minutes, color_hex)
            VALUES ($id, $cal, $title, $notes, $loc, $kind,
                    $startMs, $endMs, $tz, $startDate, $endDate,
                    $rev, $created, $updated, $deleted, $reminder, $color)
            ON CONFLICT(id) DO UPDATE SET
                calendar_id = excluded.calendar_id, title = excluded.title, notes = excluded.notes,
                location = excluded.location, timing_kind = excluded.timing_kind,
                start_utc_ms = excluded.start_utc_ms, end_utc_ms = excluded.end_utc_ms, tz_id = excluded.tz_id,
                start_date = excluded.start_date, end_date = excluded.end_date,
                revision = excluded.revision, updated_ms = excluded.updated_ms,
                deleted_ms = excluded.deleted_ms, reminder_minutes = excluded.reminder_minutes,
                color_hex = excluded.color_hex
            """;
        cmd.Parameters.AddWithValue("$id", row.Id);
        cmd.Parameters.AddWithValue("$cal", row.CalendarId);
        cmd.Parameters.AddWithValue("$title", row.Title);
        cmd.Parameters.AddWithValue("$notes", row.Notes ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$loc", row.Location ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$kind", row.TimingKind);
        cmd.Parameters.AddWithValue("$startMs", row.StartUtcMs ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$endMs", row.EndUtcMs ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$tz", row.TimeZoneId ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$startDate", row.StartDate ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$endDate", row.EndDate ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$rev", row.Revision);
        cmd.Parameters.AddWithValue("$created", row.CreatedMs);
        cmd.Parameters.AddWithValue("$updated", row.UpdatedMs);
        cmd.Parameters.AddWithValue("$deleted", row.DeletedMs ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$reminder", row.ReminderMinutes ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$color", row.ColorHex ?? (object)DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Marks an event deleted without removing the row. The stamp is written by the caller's clock, so a
    /// deletion is auditable and a later repair can tell when it happened.
    /// </summary>
    public async Task<bool> SoftDeleteAsync(EventId id, Instant now, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE events
               SET deleted_ms = $now, revision = revision + 1, updated_ms = $now
             WHERE id = $id AND deleted_ms IS NULL
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<QueryResult<CalendarEvent>> GetEventAsync(EventId id, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        // A soft-deleted event is still readable by id: deletion is not meant to make data unrecoverable.
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return await ReadAll(cmd, ct);
    }

    public async Task<QueryResult<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE timing_kind = 0 AND deleted_ms IS NULL AND start_utc_ms < $to AND end_utc_ms > $from ORDER BY start_utc_ms";
        cmd.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$to", toUtcExclusive.ToUnixTimeMilliseconds());
        return await ReadAll(cmd, ct);
    }

    public async Task<QueryResult<CalendarEvent>> GetAllDayEventsAsync(LocalDate from, LocalDate toInclusive, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE timing_kind = 1 AND deleted_ms IS NULL AND start_date <= $to AND end_date >= $from ORDER BY start_date";
        cmd.Parameters.AddWithValue("$from", DatePattern.Format(from));
        cmd.Parameters.AddWithValue("$to", DatePattern.Format(toInclusive));
        return await ReadAll(cmd, ct);
    }

    /// <summary>
    /// Reads every event row, deleted ones included, and reports which cannot be mapped. Read-only by design:
    /// the diagnostic path never repairs, hides or deletes a record, so a user's data is never altered by
    /// inspection.
    /// </summary>
    public async Task<DatabaseScanReport> ScanEventsAsync(CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events";
        await using var r = await cmd.ExecuteReaderAsync(ct);

        var total = 0;
        var valid = 0;
        var rejected = new List<RecordRejection>();
        while (await r.ReadAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            total++;
            if (EventMapper.TryMap(Read(r), out _, out var rejection))
            {
                valid++;
            }
            else if (rejection is not null)
            {
                rejected.Add(rejection);
                onRejected?.Invoke(rejection);
            }
        }

        return new DatabaseScanReport(total, valid, rejected);
    }

    private async Task<QueryResult<CalendarEvent>> ReadAll(SqliteCommand cmd, CancellationToken ct)
    {
        var items = new List<CalendarEvent>();
        var rejected = new List<RecordRejection>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            ct.ThrowIfCancellationRequested();
            if (EventMapper.TryMap(Read(r), out var mapped, out var rejection))
            {
                items.Add(mapped!);
            }
            else if (rejection is not null)
            {
                rejected.Add(rejection);
                onRejected?.Invoke(rejection);
            }
        }

        return new QueryResult<CalendarEvent>(items, rejected);
    }

    private static EventRecord Read(SqliteDataReader r) => new(
        r.GetValue(0), r.GetValue(1), r.GetValue(2), r.GetValue(3), r.GetValue(4), r.GetValue(5),
        r.GetValue(6), r.GetValue(7), r.GetValue(8), r.GetValue(9), r.GetValue(10),
        r.GetValue(11), r.GetValue(12), r.GetValue(13), r.GetValue(14), r.GetValue(15), r.GetValue(16));

    private void Rejected(List<RecordRejection> into, string table, string? recordId, RecordRejectionReason reason, string detail)
    {
        var rejection = new RecordRejection(table, recordId ?? "(unreadable)", reason, detail);
        into.Add(rejection);
        onRejected?.Invoke(rejection);
    }

    private static string? ReadStringOrNull(SqliteDataReader r, int ordinal) => r.IsDBNull(ordinal) ? null : r.GetString(ordinal);
}
