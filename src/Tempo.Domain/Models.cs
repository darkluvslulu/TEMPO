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

/// <summary>
/// An optional reminder: the number of minutes before the event's start at which to notify.
/// The minimum is 0 (at the time of the event); the maximum is four weeks, which is beyond anything a
/// calendar UI offers and exists only to reject nonsense values before they reach storage.
/// </summary>
public sealed record EventReminder
{
    public const int MaxMinutesBefore = 28 * 24 * 60;

    public EventReminder(int minutesBefore)
    {
        if (minutesBefore < 0 || minutesBefore > MaxMinutesBefore)
            throw new ArgumentOutOfRangeException(nameof(minutesBefore), minutesBefore,
                $"A reminder must be between 0 and {MaxMinutesBefore} minutes before the event.");
        MinutesBefore = minutesBefore;
    }

    public int MinutesBefore { get; }
}

/// <summary>
/// A partial edit. Each property is a <see cref="Change{T}"/> so an omitted field is untouched and a
/// field set to null is genuinely cleared; there is no way to express "clear" with a nullable parameter.
/// </summary>
public sealed record EventEdit
{
    public Change<string> Title { get; init; }
    public Change<EventTiming> Timing { get; init; }
    public Change<string?> Notes { get; init; }
    public Change<string?> Location { get; init; }
    public Change<EventReminder?> Reminder { get; init; }

    /// <summary>A colour for this event alone; null means it follows its calendar. A leading '#' is optional.</summary>
    public Change<string?> ColorHex { get; init; }

    public static EventEdit Empty => new();
}

/// <summary>
/// An event on a calendar. All-day events carry date-only values and timed events carry zoned date-times,
/// so a stored event never has to be interpreted by guessing time zones from a UTC timestamp.
/// </summary>
public sealed record CalendarEvent
{
    public required EventId Id { get; init; }
    public required CalendarId CalendarId { get; init; }
    public required string Title { get; init; }
    public string? Notes { get; init; }
    public string? Location { get; init; }
    public required EventTiming Timing { get; init; }

    /// <summary>Optional reminder; null means no reminder.</summary>
    public EventReminder? Reminder { get; init; }

    /// <summary>A colour overriding the calendar's own, as <c>#RRGGBB</c>; null means inherit.</summary>
    public string? ColorHex { get; init; }

    /// <summary>Set when the event was deleted. Deleted events stay in storage so a deletion is reversible.</summary>
    public Instant? DeletedAt { get; init; }

    /// <summary>Local revision counter (not the server-assigned sync revision; see docs/SYNC_PROTOCOL.md).</summary>
    public long Revision { get; init; } = 1;
    public required Instant CreatedAt { get; init; }
    public required Instant UpdatedAt { get; init; }

    /// <summary>True for a soft-deleted event; such events are excluded from every calendar query.</summary>
    public bool IsDeleted => DeletedAt is not null;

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

    /// <summary>Renames and/or retimes an event; other properties are untouched.</summary>
    public CalendarEvent Edit(string? title, EventTiming? timing, Instant now) =>
        Edit(new EventEdit
        {
            Title = title is null ? Change.None<string>() : Change.To(title),
            Timing = timing is null ? Change.None<EventTiming>() : Change.To(timing),
        }, now);

    /// <summary>
    /// Applies a partial edit. The revision always advances, even when the edit changes nothing, so a
    /// caller can tell that an edit was processed; <see cref="UpdatedAt"/> is the clock the caller supplied
    /// rather than a hidden ambient one.
    /// </summary>
    public CalendarEvent Edit(EventEdit edit, Instant now)
    {
        ArgumentNullException.ThrowIfNull(edit);

        var title = edit.Title.HasValue
            ? (string.IsNullOrWhiteSpace(edit.Title.Value)
                ? throw new ArgumentException("Title is required.", nameof(edit))
                : edit.Title.Value.Trim())
            : Title;

        var color = edit.ColorHex.HasValue ? NormaliseColor(edit.ColorHex.Value) : ColorHex;

        return this with
        {
            Title = title,
            Timing = edit.Timing.HasValue ? edit.Timing.Value : Timing,
            Notes = edit.Notes.HasValue ? NullIfBlank(edit.Notes.Value) : Notes,
            Location = edit.Location.HasValue ? NullIfBlank(edit.Location.Value) : Location,
            Reminder = edit.Reminder.HasValue ? edit.Reminder.Value : Reminder,
            ColorHex = color,
            Revision = Revision + 1,
            UpdatedAt = now
        };
    }

    /// <summary>Marks the event deleted without removing the row. Idempotent: deleting twice keeps the first stamp.</summary>
    public CalendarEvent Delete(Instant now) => IsDeleted
        ? this
        : this with { DeletedAt = now, Revision = Revision + 1, UpdatedAt = now };

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Validates and upper-cases a colour so the same colour is stored the same way every time.</summary>
    private static string? NormaliseColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var hex = value.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (hex.Length != 7 || !hex[1..].All(Uri.IsHexDigit))
            throw new ArgumentException($"'{value}' is not a #RRGGBB colour.", nameof(value));
        return hex.ToUpperInvariant();
    }
}
