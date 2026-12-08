using NodaTime;

namespace Tempo.Domain;

public sealed record TempoCalendar(CalendarId Id, string Name, string ColorHex, string TimeZoneId)
{
    public static TempoCalendar Create(string name, string colorHex = "#0A84FF", string timeZoneId = "UTC")
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Calendar name is required.", nameof(name));
        return new TempoCalendar(CalendarId.New(), name.Trim(), colorHex, timeZoneId);
    }
}

public sealed record CalendarEvent
{
    public required EventId Id { get; init; }
    public required CalendarId CalendarId { get; init; }
    public required string Title { get; init; }
    public string? Notes { get; init; }
    public string? Location { get; init; }
    public required EventTiming Timing { get; init; }

    /// <summary>Local revision counter (not the server-assigned sync revision; see docs/SYNC_PROTOCOL.md).</summary>
    public long Revision { get; init; } = 1;
    public required Instant CreatedAt { get; init; }
    public required Instant UpdatedAt { get; init; }

    public static CalendarEvent Create(CalendarId calendarId, string title, EventTiming timing, Instant now)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("Event title is required.", nameof(title));
        return new CalendarEvent
        {
            Id = EventId.New(),
            CalendarId = calendarId,
            Title = title.Trim(),
            Timing = timing,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public CalendarEvent Edit(string? title, EventTiming? timing, Instant now) => this with
    {
        Title = title is null ? Title : (string.IsNullOrWhiteSpace(title) ? throw new ArgumentException("Title is required.", nameof(title)) : title.Trim()),
        Timing = timing ?? Timing,
        Revision = Revision + 1,
        UpdatedAt = now
    };
}
