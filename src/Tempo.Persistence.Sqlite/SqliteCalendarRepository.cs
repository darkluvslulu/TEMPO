using Microsoft.Data.Sqlite;
using NodaTime;
using NodaTime.Text;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite;

/// <summary>
/// SQLite-backed repository. Reads never let one bad row hide the rest: mapping happens per row and a
/// rejected row is reported through <see cref="QueryResult{T}.Rejected"/> instead of aborting the query.
/// Nothing here modifies, deletes or rewrites a rejected row.
/// </summary>
public sealed class SqliteCalendarRepository(SqliteConnectionFactory factory, Action<RecordRejection>? onRejected = null)
    : ICalendarRepository
{
    private static readonly LocalDatePattern DatePattern = LocalDatePattern.Iso;

    private const string EventColumns =
        "id, calendar_id, title, notes, location, timing_kind, start_utc_ms, end_utc_ms, tz_id, start_date, end_date, revision, created_ms, updated_ms";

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
            try
            {
                items.Add(new TempoCalendar(
                    new CalendarId(ParseGuid(rawId, "calendar id")),
                    r.GetString(1),
                    r.GetString(2),
                    r.GetString(3)));
            }
            catch (Exception ex) when (IsRecordFault(ex))
            {
                Rejected(rejected, "calendars", rawId, RecordRejectionReason.MalformedIdentifier, ex.Message);
            }
        }

        return new QueryResult<TempoCalendar>(items, rejected);
    }

    public async Task UpsertEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        var (startMs, endMs, tzId, startDate, endDate) = Encode(calendarEvent.Timing);

        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO events (id, calendar_id, title, notes, location, timing_kind,
                                start_utc_ms, end_utc_ms, tz_id, start_date, end_date,
                                revision, created_ms, updated_ms)
            VALUES ($id, $cal, $title, $notes, $loc, $kind,
                    $startMs, $endMs, $tz, $startDate, $endDate,
                    $rev, $created, $updated)
            ON CONFLICT(id) DO UPDATE SET
                calendar_id = excluded.calendar_id, title = excluded.title, notes = excluded.notes,
                location = excluded.location, timing_kind = excluded.timing_kind,
                start_utc_ms = excluded.start_utc_ms, end_utc_ms = excluded.end_utc_ms, tz_id = excluded.tz_id,
                start_date = excluded.start_date, end_date = excluded.end_date,
                revision = excluded.revision, updated_ms = excluded.updated_ms
            """;
        cmd.Parameters.AddWithValue("$id", calendarEvent.Id.ToString());
        cmd.Parameters.AddWithValue("$cal", calendarEvent.CalendarId.ToString());
        cmd.Parameters.AddWithValue("$title", calendarEvent.Title);
        cmd.Parameters.AddWithValue("$notes", (object?)calendarEvent.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$loc", (object?)calendarEvent.Location ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$kind", calendarEvent.Timing is EventTiming.AllDay ? 1 : 0);
        cmd.Parameters.AddWithValue("$startMs", (object?)startMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$endMs", (object?)endMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tz", (object?)tzId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$startDate", (object?)startDate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$endDate", (object?)endDate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rev", calendarEvent.Revision);
        cmd.Parameters.AddWithValue("$created", calendarEvent.CreatedAt.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$updated", calendarEvent.UpdatedAt.ToUnixTimeMilliseconds());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<QueryResult<CalendarEvent>> GetEventAsync(EventId id, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return await ReadAll(cmd, ct);
    }

    public async Task<QueryResult<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE timing_kind = 0 AND start_utc_ms < $to AND end_utc_ms > $from ORDER BY start_utc_ms";
        cmd.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$to", toUtcExclusive.ToUnixTimeMilliseconds());
        return await ReadAll(cmd, ct);
    }

    public async Task<QueryResult<CalendarEvent>> GetAllDayEventsAsync(LocalDate from, LocalDate toInclusive, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE timing_kind = 1 AND start_date <= $to AND end_date >= $from ORDER BY start_date";
        cmd.Parameters.AddWithValue("$from", DatePattern.Format(from));
        cmd.Parameters.AddWithValue("$to", DatePattern.Format(toInclusive));
        return await ReadAll(cmd, ct);
    }

    /// <summary>
    /// Reads every event row and reports which ones cannot be mapped. Read-only by design: the diagnostic
    /// path never repairs, hides or deletes a record, so a user's data is never altered by inspection.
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
            if (TryMap(r, rejected) is not null) valid++;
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
            if (TryMap(r, rejected) is { } mapped) items.Add(mapped);
        }

        return new QueryResult<CalendarEvent>(items, rejected);
    }

    /// <summary>Maps one row; returns null and records a rejection when the row cannot be trusted.</summary>
    private CalendarEvent? TryMap(SqliteDataReader r, List<RecordRejection> rejected)
    {
        var rawId = ReadStringOrNull(r, 0);
        var rawKind = ReadInt32OrNull(r, 5);

        if (rawKind is not (0 or 1))
        {
            Rejected(rejected, "events", rawId, RecordRejectionReason.UnknownTimingKind,
                $"timing_kind is {(rawKind?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "NULL")}; expected 0 (timed) or 1 (all-day).");
            return null;
        }

        try
        {
            return rawKind == 0 ? MapTimed(r, rejected) : MapAllDay(r, rejected);
        }
        catch (Exception ex) when (IsRecordFault(ex))
        {
            Rejected(rejected, "events", rawId, Classify(ex), ex.Message);
            return null;
        }
    }

    private CalendarEvent? MapTimed(SqliteDataReader r, List<RecordRejection> rejected)
    {
        var rawId = ReadStringOrNull(r, 0);
        var tzId = ReadStringOrNull(r, 8);
        var startMs = ReadInt64OrNull(r, 6);
        var endMs = ReadInt64OrNull(r, 7);
        if (tzId is null || startMs is null || endMs is null)
        {
            Rejected(rejected, "events", rawId, RecordRejectionReason.MissingField,
                "A timed event requires tz_id, start_utc_ms and end_utc_ms.");
            return null;
        }

        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tzId);
        if (zone is null)
        {
            Rejected(rejected, "events", rawId, RecordRejectionReason.UnknownTimeZone,
                $"tz_id '{tzId}' is not in the bundled IANA database (TZDB {TzdbVersions.Current}).");
            return null;
        }

        var start = Instant.FromUnixTimeMilliseconds(startMs.Value).InZone(zone);
        var end = Instant.FromUnixTimeMilliseconds(endMs.Value).InZone(zone);
        return Build(r, EventTiming.CreateTimed(start, end));
    }

    private CalendarEvent? MapAllDay(SqliteDataReader r, List<RecordRejection> rejected)
    {
        var rawId = ReadStringOrNull(r, 0);
        var rawStart = ReadStringOrNull(r, 9);
        var rawEnd = ReadStringOrNull(r, 10);
        if (rawStart is null || rawEnd is null)
        {
            Rejected(rejected, "events", rawId, RecordRejectionReason.MissingField,
                "An all-day event requires start_date and end_date.");
            return null;
        }

        if (!TryParseDate(rawStart, "start_date", rejected, rawId, out var start)) return null;
        if (!TryParseDate(rawEnd, "end_date", rejected, rawId, out var end)) return null;
        return Build(r, EventTiming.CreateAllDay(start, end));
    }

    private bool TryParseDate(string raw, string column, List<RecordRejection> rejected, string? recordId, out LocalDate value)
    {
        var parsed = DatePattern.Parse(raw);
        value = parsed.Success ? parsed.Value : default;
        if (parsed.Success) return true;

        Rejected(rejected, "events", recordId, RecordRejectionReason.InvalidDate,
            $"{column} '{raw}' is not an ISO yyyy-MM-dd date: {parsed.Exception.Message}");
        return false;
    }

    private static CalendarEvent Build(SqliteDataReader r, EventTiming timing) => new()
    {
        Id = new EventId(ParseGuid(ReadStringOrNull(r, 0), "event id")),
        CalendarId = new CalendarId(ParseGuid(ReadStringOrNull(r, 1), "calendar_id")),
        Title = r.GetString(2),
        Notes = r.IsDBNull(3) ? null : r.GetString(3),
        Location = r.IsDBNull(4) ? null : r.GetString(4),
        Timing = timing,
        Revision = r.GetInt64(11),
        CreatedAt = Instant.FromUnixTimeMilliseconds(r.GetInt64(12)),
        UpdatedAt = Instant.FromUnixTimeMilliseconds(r.GetInt64(13))
    };

    private void Rejected(List<RecordRejection> into, string table, string? recordId, RecordRejectionReason reason, string detail)
    {
        var rejection = new RecordRejection(table, recordId ?? "(unreadable)", reason, detail);
        into.Add(rejection);
        onRejected?.Invoke(rejection);
    }

    private static RecordRejectionReason Classify(Exception ex) => ex switch
    {
        FormatException => RecordRejectionReason.MalformedIdentifier,
        ArgumentException when ex.Message.Contains("All-day", StringComparison.Ordinal) => RecordRejectionReason.InvalidAllDayRange,
        ArgumentException => RecordRejectionReason.InvalidTimedRange,
        InvalidCastException => RecordRejectionReason.MissingField,
        _ => RecordRejectionReason.UnreadableRecord
    };

    /// <summary>Exceptions that mean "this row is bad", as opposed to "the database or the caller failed".</summary>
    private static bool IsRecordFault(Exception ex) =>
        ex is ArgumentException or InvalidCastException or FormatException or OverflowException;

    private static Guid ParseGuid(string? raw, string what)
    {
        if (raw is null) throw new InvalidCastException($"{what} is NULL.");
        return Guid.TryParse(raw, out var g) ? g : throw new FormatException($"{what} '{raw}' is not a GUID.");
    }

    private static string? ReadStringOrNull(SqliteDataReader r, int ordinal) => r.IsDBNull(ordinal) ? null : r.GetString(ordinal);

    private static long? ReadInt64OrNull(SqliteDataReader r, int ordinal) => r.IsDBNull(ordinal) ? null : r.GetInt64(ordinal);

    private static int? ReadInt32OrNull(SqliteDataReader r, int ordinal) => r.IsDBNull(ordinal) ? null : r.GetInt32(ordinal);

    private static (long? StartMs, long? EndMs, string? TzId, string? StartDate, string? EndDate) Encode(EventTiming timing) =>
        timing switch
        {
            EventTiming.Timed t => (t.Start.ToInstant().ToUnixTimeMilliseconds(), t.End.ToInstant().ToUnixTimeMilliseconds(), t.Start.Zone.Id, null, null),
            EventTiming.AllDay a => (null, null, null, DatePattern.Format(a.Start), DatePattern.Format(a.EndInclusive)),
            _ => throw new ArgumentException("Unknown event timing.", nameof(timing))
        };
}
