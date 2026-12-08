using System.Globalization;
using NodaTime;
using NodaTime.Text;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite;

/// <summary>
/// The one place a stored row becomes a domain event and a domain event becomes a stored row.
/// <para>
/// Both directions live here on purpose: encoding and decoding that are written apart drift apart, and a
/// field added to one side but not the other is exactly how properties disappear on save. Tests exercise
/// domain → record → domain for every property, including DST, leap days and nullable fields.
/// </para>
/// <para>
/// A row that cannot be trusted is reported as a <see cref="RecordRejection"/> rather than throwing, so one
/// bad row never hides the rest of the calendar. Nothing here writes, repairs or deletes a row.
/// </para>
/// </summary>
public static class EventMapper
{
    public const long TimedKind = 0;
    public const long AllDayKind = 1;

    private static readonly LocalDatePattern IsoDate = LocalDatePattern.Iso;
    private static readonly string[] DateFormats = ["yyyy-MM-dd"];

    /// <summary>Encodes a domain event into the exact values storage will hold.</summary>
    public static EventRecord ToRecord(CalendarEvent calendarEvent)
    {
        ArgumentNullException.ThrowIfNull(calendarEvent);

        var record = calendarEvent.Timing switch
        {
            EventTiming.Timed timed => new EventRecord(
                calendarEvent.Id.ToString(),
                calendarEvent.CalendarId.ToString(),
                calendarEvent.Title,
                calendarEvent.Notes,
                calendarEvent.Location,
                TimedKind,
                timed.Start.ToInstant().ToUnixTimeMilliseconds(),
                timed.End.ToInstant().ToUnixTimeMilliseconds(),
                timed.Start.Zone.Id,
                null,
                null,
                calendarEvent.Revision,
                calendarEvent.CreatedAt.ToUnixTimeMilliseconds(),
                calendarEvent.UpdatedAt.ToUnixTimeMilliseconds(),
                calendarEvent.DeletedAt?.ToUnixTimeMilliseconds(),
                calendarEvent.Reminder?.MinutesBefore,
                calendarEvent.ColorHex),

            EventTiming.AllDay allDay => new EventRecord(
                calendarEvent.Id.ToString(),
                calendarEvent.CalendarId.ToString(),
                calendarEvent.Title,
                calendarEvent.Notes,
                calendarEvent.Location,
                AllDayKind,
                null,
                null,
                null,
                IsoDate.Format(allDay.Start),
                IsoDate.Format(allDay.EndInclusive),
                calendarEvent.Revision,
                calendarEvent.CreatedAt.ToUnixTimeMilliseconds(),
                calendarEvent.UpdatedAt.ToUnixTimeMilliseconds(),
                calendarEvent.DeletedAt?.ToUnixTimeMilliseconds(),
                calendarEvent.Reminder?.MinutesBefore,
                calendarEvent.ColorHex),

            _ => throw new ArgumentException($"Unknown event timing '{calendarEvent.Timing.GetType().Name}'.", nameof(calendarEvent))
        };

        return record;
    }

    /// <summary>
    /// Decodes one stored row. Returns false and a rejection when the row cannot be represented; the caller
    /// keeps every other row and reports this one.
    /// </summary>
    public static bool TryMap(EventRecord row, out CalendarEvent? value, out RecordRejection? rejection)
    {
        ArgumentNullException.ThrowIfNull(row);

        try
        {
            value = Map(row);
            rejection = null;
            return true;
        }
        catch (RecordFault fault)
        {
            value = null;
            rejection = new RecordRejection("events", AsText(row.Id) ?? "(unreadable)", fault.Reason, fault.Message);
            return false;
        }
    }

    /// <summary>Maps a row or throws <see cref="RecordFault"/>. Used by <see cref="TryMap"/> and by tests.</summary>
    public static CalendarEvent Map(EventRecord row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var kind = AsLong(row.TimingKind, "timing_kind", RecordRejectionReason.MissingField)
            ?? throw Fault(RecordRejectionReason.MissingField, "timing_kind is NULL.");

        if (kind is not (TimedKind or AllDayKind))
        {
            throw Fault(RecordRejectionReason.UnknownTimingKind,
                $"timing_kind is {kind.ToString(CultureInfo.InvariantCulture)}; expected 0 (timed) or 1 (all-day).");
        }

        EventTiming timing = kind == TimedKind ? MapTimed(row) : MapAllDay(row);

        var title = AsString(row.Title, "title");
        if (string.IsNullOrWhiteSpace(title))
            throw Fault(RecordRejectionReason.MissingField, "title is empty.");

        var ev = new CalendarEvent
        {
            Id = new EventId(AsGuid(row.Id, "id")),
            CalendarId = new CalendarId(AsGuid(row.CalendarId, "calendar_id")),
            Title = title,
            Notes = AsStringOrNull(row.Notes),
            Location = AsStringOrNull(row.Location),
            Timing = timing,
            Reminder = MapReminder(row.ReminderMinutes),
            ColorHex = MapColor(row.ColorHex),
            DeletedAt = AsLongOrNull(row.DeletedMs, "deleted_ms") is { } deleted
                ? Instant.FromUnixTimeMilliseconds(deleted)
                : null,
            Revision = AsLong(row.Revision, "revision", RecordRejectionReason.MissingField) ?? 1,
            CreatedAt = MapInstant(row.CreatedMs, "created_ms"),
            UpdatedAt = MapInstant(row.UpdatedMs, "updated_ms")
        };

        return ev;
    }

    private static EventTiming.Timed MapTimed(EventRecord row)
    {
        var tzId = AsString(row.TimeZoneId, "tz_id");
        var startMs = AsLong(row.StartUtcMs, "start_utc_ms", RecordRejectionReason.MissingField);
        var endMs = AsLong(row.EndUtcMs, "end_utc_ms", RecordRejectionReason.MissingField);

        if (startMs is null || endMs is null)
            throw Fault(RecordRejectionReason.MissingField, "A timed event requires start_utc_ms and end_utc_ms.");

        if (tzId is null)
            throw Fault(RecordRejectionReason.MissingField, "A timed event requires tz_id.");

        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(tzId);
        if (zone is null)
        {
            throw Fault(RecordRejectionReason.UnknownTimeZone,
                $"tz_id '{tzId}' is not in the bundled IANA database (TZDB {TzdbVersions.Current}).");
        }

        var start = Instant.FromUnixTimeMilliseconds(startMs.Value).InZone(zone);
        var end = Instant.FromUnixTimeMilliseconds(endMs.Value).InZone(zone);
        try
        {
            return EventTiming.CreateTimed(start, end);
        }
        catch (ArgumentException ex)
        {
            throw Fault(RecordRejectionReason.InvalidTimedRange, ex.Message);
        }
    }

    private static EventTiming.AllDay MapAllDay(EventRecord row)
    {
        var start = AsLocalDate(row.StartDate, "start_date");
        var end = AsLocalDate(row.EndDate, "end_date");
        try
        {
            return EventTiming.CreateAllDay(start, end);
        }
        catch (ArgumentException ex)
        {
            throw Fault(RecordRejectionReason.InvalidAllDayRange, ex.Message);
        }
    }

    private static EventReminder? MapReminder(object? raw)
    {
        if (raw is null || raw is DBNull) return null;
        var minutes = AsLong(raw, "reminder_minutes", RecordRejectionReason.InvalidReminder)
            ?? throw Fault(RecordRejectionReason.InvalidReminder, "reminder_minutes is NULL but not absent.");
        try
        {
            return new EventReminder(checked((int)minutes));
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            throw Fault(RecordRejectionReason.InvalidReminder,
                $"reminder_minutes {minutes.ToString(CultureInfo.InvariantCulture)} is outside 0–{EventReminder.MaxMinutesBefore}.");
        }
    }

    private static string? MapColor(object? raw)
    {
        var hex = AsStringOrNull(raw);
        if (hex is null) return null;
        var trimmed = hex.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#' || !trimmed[1..].All(Uri.IsHexDigit))
            throw Fault(RecordRejectionReason.InvalidColor, $"color_hex '{hex}' is not a #RRGGBB value.");
        return trimmed.ToUpperInvariant();
    }

    private static Instant MapInstant(object? raw, string column)
    {
        var ms = AsLong(raw, column, RecordRejectionReason.MissingField)
            ?? throw Fault(RecordRejectionReason.MissingField, $"{column} is NULL.");
        return Instant.FromUnixTimeMilliseconds(ms);
    }

    private static LocalDate AsLocalDate(object? raw, string column)
    {
        var text = AsString(raw, column);
        if (text is null)
            throw Fault(RecordRejectionReason.MissingField, $"{column} is NULL.");

        // Strict "yyyy-MM-dd" only. Accepting a culture-dependent date would make the same database mean
        // different days on different machines, and would silently reinterpret a day/month swap.
        if (!DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            throw Fault(RecordRejectionReason.InvalidDate,
                $"{column} '{text}' is not an ISO yyyy-MM-dd date.");
        }

        return new LocalDate(parsed.Year, parsed.Month, parsed.Day);
    }

    private static Guid AsGuid(object? raw, string column)
    {
        var text = AsString(raw, column);
        if (text is null)
            throw Fault(RecordRejectionReason.MalformedIdentifier, $"{column} is NULL.");

        if (!Guid.TryParse(text, out var value) || value == Guid.Empty)
            throw Fault(RecordRejectionReason.MalformedIdentifier, $"{column} '{text}' is not a GUID.");
        return value;
    }

    private static long? AsLong(object? raw, string column, RecordRejectionReason reason)
    {
        switch (raw)
        {
            case null or DBNull:
                return null;
            case long l:
                return l;
            case int i:
                return i;
            case string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                return parsed;
            default:
                throw Fault(RecordRejectionReason.UnreadableRecord,
                    $"{column} holds {Describe(raw)} instead of a whole number.");
        }
    }

    private static long? AsLongOrNull(object? raw, string column) => AsLong(raw, column, RecordRejectionReason.MissingField);

    private static string? AsStringOrNull(object? raw) => raw switch
    {
        null or DBNull => null,
        string s => s,
        _ => raw.ToString()
    };

    private static string? AsString(object? raw, string column)
    {
        if (raw is null or DBNull) return null;
        // A BLOB or a numeric id would parse as text but never compare equal to a stored GUID or date;
        // rejecting it is honest, silently stringifying it is not. The column exists, so this is a
        // record-level fault rather than a missing field.
        if (raw is not string)
            throw Fault(RecordRejectionReason.UnreadableRecord, $"{column} holds {Describe(raw)} instead of text.");
        return (string)raw;
    }

    private static string Describe(object? raw) => raw is null ? "NULL" : $"{raw.GetType().Name} '{raw}'";

    private static string? AsText(object? raw) => raw is string s ? s : raw?.ToString();

    private static RecordFault Fault(RecordRejectionReason reason, string message) => new(reason, message);

    /// <summary>A row-level problem: the record is unusable, the database is not.</summary>
    private sealed class RecordFault(RecordRejectionReason reason, string message) : Exception(message)
    {
        public RecordRejectionReason Reason { get; } = reason;
    }
}
