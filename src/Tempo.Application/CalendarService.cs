using NodaTime;
using Tempo.Domain;

namespace Tempo.Application;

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

    public async Task<CalendarEvent?> RenameEventAsync(EventId id, string newTitle, CancellationToken ct = default)
    {
        var existing = await repository.GetEventAsync(id, ct);
        if (existing is null) return null;
        var updated = existing.Edit(newTitle, null, clock.GetCurrentInstant());
        await repository.UpsertEventAsync(updated, ct);
        return updated;
    }

    public Task<IReadOnlyList<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default)
        => repository.GetTimedEventsAsync(from, toUtcExclusive, ct);
}
