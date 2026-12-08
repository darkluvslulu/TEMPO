using NodaTime;
using Tempo.Domain;

namespace Tempo.Application;

/// <summary>
/// Durable event storage.
/// </summary>
/// <remarks>
/// Reads return a <see cref="QueryResult{T}"/>: valid records plus any rows that could not be mapped.
/// A malformed row never removes valid events from a result and is never modified by a read.
/// </remarks>
public interface ICalendarRepository
{
    Task AddCalendarAsync(TempoCalendar calendar, CancellationToken ct = default);

    Task<QueryResult<TempoCalendar>> GetCalendarsAsync(CancellationToken ct = default);

    Task UpsertEventAsync(CalendarEvent calendarEvent, CancellationToken ct = default);

    /// <summary>
    /// Marks an event deleted without removing it. Returns false when the event does not exist or was
    /// already deleted, so a caller can tell "nothing to delete" from "deleted now".
    /// </summary>
    Task<bool> SoftDeleteAsync(EventId id, Instant now, CancellationToken ct = default);

    /// <summary>Returns zero or one events; a stored row that cannot be mapped comes back as a rejection.</summary>
    Task<QueryResult<CalendarEvent>> GetEventAsync(EventId id, CancellationToken ct = default);

    /// <summary>Timed events overlapping [from, toUtcExclusive).</summary>
    Task<QueryResult<CalendarEvent>> GetTimedEventsAsync(Instant from, Instant toUtcExclusive, CancellationToken ct = default);

    /// <summary>All-day events overlapping the inclusive date range.</summary>
    Task<QueryResult<CalendarEvent>> GetAllDayEventsAsync(LocalDate from, LocalDate toInclusive, CancellationToken ct = default);
}
