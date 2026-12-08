using NodaTime;
using Tempo.Domain;

namespace Tempo.Application;

public interface ICalendarRepository
{
    Task AddCalendarAsync(TempoCalendar calendar, CancellationToken ct = default);
    Task<IReadOnlyList<TempoCalendar>> GetCalendarsAsync(CancellationToken ct = default);
    Task UpsertEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default);
    Task<CalendarEvent?> GetEventAsync(EventId id, CancellationToken ct = default);
    /// <summary>Timed events overlapping [from, toUtcExclusive).</summary>
    Task<IReadOnlyList<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default);
    /// <summary>All-day events overlapping the inclusive date range.</summary>
    Task<IReadOnlyList<CalendarEvent>> GetAllDayEventsAsync(LocalDate from, LocalDate toInclusive, CancellationToken ct = default);
}
