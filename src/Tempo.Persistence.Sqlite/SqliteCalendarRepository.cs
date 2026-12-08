using Microsoft.Data.Sqlite;
using NodaTime;
using NodaTime.Text;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite;

public sealed class SqliteCalendarRepository(SqliteConnectionFactory factory) : ICalendarRepository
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

    public async Task<IReadOnlyList<TempoCalendar>> GetCalendarsAsync(CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, color_hex, time_zone_id FROM calendars ORDER BY name";
        var list = new List<TempoCalendar>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new TempoCalendar(new CalendarId(Guid.Parse(r.GetString(0))), r.GetString(1), r.GetString(2), r.GetString(3)));
        return list;
    }

    public async Task UpsertEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
INSERT INTO events ({EventColumns})
VALUES ($id, $cal, $title, $notes, $loc, $kind, $s, $e, $tz, $sd, $ed, $rev, $created, $updated)
ON CONFLICT(id) DO UPDATE SET
  calendar_id = excluded.calendar_id, title = excluded.title, notes = excluded.notes, location = excluded.location,
  timing_kind = excluded.timing_kind, start_utc_ms = excluded.start_utc_ms, end_utc_ms = excluded.end_utc_ms,
  tz_id = excluded.tz_id, start_date = excluded.start_date, end_date = excluded.end_date,
  revision = excluded.revision, updated_ms = excluded.updated_ms;";

        cmd.Parameters.AddWithValue("$id", calendarEvent.Id.ToString());
        cmd.Parameters.AddWithValue("$cal", calendarEvent.CalendarId.ToString());
        cmd.Parameters.AddWithValue("$title", calendarEvent.Title);
        cmd.Parameters.AddWithValue("$notes", (object?)calendarEvent.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$loc", (object?)calendarEvent.Location ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rev", calendarEvent.Revision);
        cmd.Parameters.AddWithValue("$created", calendarEvent.CreatedAt.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$updated", calendarEvent.UpdatedAt.ToUnixTimeMilliseconds());

        switch (calendarEvent.Timing)
        {
            case EventTiming.Timed t:
                cmd.Parameters.AddWithValue("$kind", 0);
                cmd.Parameters.AddWithValue("$s", t.Start.ToInstant().ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$e", t.End.ToInstant().ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$tz", t.Start.Zone.Id);
                cmd.Parameters.AddWithValue("$sd", DBNull.Value);
                cmd.Parameters.AddWithValue("$ed", DBNull.Value);
                break;
            case EventTiming.AllDay a:
                cmd.Parameters.AddWithValue("$kind", 1);
                cmd.Parameters.AddWithValue("$s", DBNull.Value);
                cmd.Parameters.AddWithValue("$e", DBNull.Value);
                cmd.Parameters.AddWithValue("$tz", DBNull.Value);
                cmd.Parameters.AddWithValue("$sd", DatePattern.Format(a.Start));
                cmd.Parameters.AddWithValue("$ed", DatePattern.Format(a.EndInclusive));
                break;
            default:
                throw new InvalidOperationException("Unknown timing type.");
        }
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<CalendarEvent?> GetEventAsync(EventId id, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Map(r) : null;
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE timing_kind = 0 AND start_utc_ms < $to AND end_utc_ms > $from ORDER BY start_utc_ms";
        cmd.Parameters.AddWithValue("$from", from.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$to", toUtcExclusive.ToUnixTimeMilliseconds());
        return await ReadAll(cmd, ct);
    }

    public async Task<IReadOnlyList<CalendarEvent>> GetAllDayEventsAsync(LocalDate from, LocalDate toInclusive, CancellationToken ct = default)
    {
        await using var conn = await factory.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {EventColumns} FROM events WHERE timing_kind = 1 AND start_date <= $to AND end_date >= $from ORDER BY start_date";
        cmd.Parameters.AddWithValue("$from", DatePattern.Format(from));
        cmd.Parameters.AddWithValue("$to", DatePattern.Format(toInclusive));
        return await ReadAll(cmd, ct);
    }

    private static async Task<IReadOnlyList<CalendarEvent>> ReadAll(SqliteCommand cmd, CancellationToken ct)
    {
        var list = new List<CalendarEvent>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(Map(r));
        return list;
    }

    private static CalendarEvent Map(SqliteDataReader r)
    {
        var kind = r.GetInt32(5);
        EventTiming timing;
        if (kind == 0)
        {
            var zone = DateTimeZoneProviders.Tzdb[r.GetString(8)];
            var s = Instant.FromUnixTimeMilliseconds(r.GetInt64(6)).InZone(zone);
            var e = Instant.FromUnixTimeMilliseconds(r.GetInt64(7)).InZone(zone);
            timing = EventTiming.CreateTimed(s, e);
        }
        else
        {
            timing = EventTiming.CreateAllDay(DatePattern.Parse(r.GetString(9)).Value, DatePattern.Parse(r.GetString(10)).Value);
        }

        return new CalendarEvent
        {
            Id = new EventId(Guid.Parse(r.GetString(0))),
            CalendarId = new CalendarId(Guid.Parse(r.GetString(1))),
            Title = r.GetString(2),
            Notes = r.IsDBNull(3) ? null : r.GetString(3),
            Location = r.IsDBNull(4) ? null : r.GetString(4),
            Timing = timing,
            Revision = r.GetInt64(11),
            CreatedAt = Instant.FromUnixTimeMilliseconds(r.GetInt64(12)),
            UpdatedAt = Instant.FromUnixTimeMilliseconds(r.GetInt64(13))
        };
    }
}
