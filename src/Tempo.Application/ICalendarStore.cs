using NodaTime;
using Tempo.Domain;

namespace Tempo.Application;

/// <summary>
/// The events and rejections loaded for one date window, plus the calendars they belong to.
/// </summary>
/// <param name="Events">Every event in range that could be mapped, deleted events excluded.</param>
/// <param name="Rejected">Rows in range that could not be mapped. Non-empty means the window is incomplete.</param>
/// <param name="Calendars">Calendars known to the store, so the UI can present real ones rather than guesses.</param>
public sealed record CalendarSnapshot(
    IReadOnlyList<CalendarEvent> Events,
    IReadOnlyList<RecordRejection> Rejected,
    IReadOnlyList<TempoCalendar> Calendars);

/// <summary>
/// The application's storage boundary: what a calendar screen needs, expressed in domain types.
/// <para>
/// Implementations decide how a window becomes a query. Callers never see SQL, table names or UTC
/// milliseconds, and the UI never talks to a connection.
/// </para>
/// </summary>
public interface ICalendarStore
{
    /// <summary>
    /// Loads all-day events overlapping the inclusive dates and timed events overlapping those days in
    /// <paramref name="zone"/>. Soft-deleted events are not returned.
    /// </summary>
    Task<CalendarSnapshot> LoadAsync(LocalDate fromInclusive, LocalDate toInclusive, DateTimeZone zone, CancellationToken ct = default);

    /// <summary>Inserts or replaces one event.</summary>
    Task SaveAsync(CalendarEvent calendarEvent, CancellationToken ct = default);

    /// <summary>Marks an event deleted. Returns false when it was already gone.</summary>
    Task<bool> DeleteAsync(EventId id, Instant now, CancellationToken ct = default);

    Task<IReadOnlyList<TempoCalendar>> GetCalendarsAsync(CancellationToken ct = default);

    Task AddCalendarAsync(TempoCalendar calendar, CancellationToken ct = default);

    /// <summary>Read-only diagnostic over every stored event, including deleted ones.</summary>
    Task<DatabaseScanReport> ScanAsync(CancellationToken ct = default);
}
