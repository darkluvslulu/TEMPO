using NodaTime;
using Tempo.Domain;

namespace Tempo.Application;

/// <summary>
/// The write and read path the desktop will use once storage is wired. Reads propagate the repository's
/// rejections rather than filtering them out, so an incomplete result is never presented as complete.
/// </summary>
public sealed class CalendarService(ICalendarRepository repository, IClock clock)
{
    public async Task<TempoCalendar> CreateCalendarAsync(string name, string colorHex, string timeZoneId, CancellationToken ct = default)
    {
        var calendar = TempoCalendar.Create(name, colorHex, timeZoneId);
        await repository.AddCalendarAsync(calendar, ct);
        return calendar;
    }

    public async Task<CalendarEvent> CreateEventAsync(CalendarId calendarId, string title, EventTiming timing, CancellationToken ct = default)
    {
        var ev = CalendarEvent.Create(calendarId, title, timing, clock.GetCurrentInstant());
        await repository.UpsertEventAsync(ev, ct);
        return ev;
    }

    /// <summary>Renames an event. Returns null when the id is not stored; a corrupt row is reported, not hidden.</summary>
    public async Task<CalendarEvent?> RenameEventAsync(EventId id, string newTitle, CancellationToken ct = default)
    {
        var found = await repository.GetEventAsync(id, ct);
        if (found.Items.Count == 0)
        {
            if (!found.IsComplete)
                throw new InvalidOperationException(
                    $"Event {id} is stored but cannot be read: {found.Rejected[0].Reason} — {found.Rejected[0].Detail}");
            return null;
        }

        var updated = found.Items[0].Edit(newTitle, null, clock.GetCurrentInstant());
        await repository.UpsertEventAsync(updated, ct);
        return updated;
    }

    public Task<QueryResult<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default)
        => repository.GetTimedEventsAsync(from, toUtcExclusive, ct);
}
