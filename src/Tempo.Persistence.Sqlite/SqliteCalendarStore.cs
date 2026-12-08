using NodaTime;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite;

/// <summary>
/// Adapts the repository to the application's storage boundary: one window becomes two indexed queries,
/// and the calendars are read alongside them so the caller never has to ask for them separately.
/// </summary>
public sealed class SqliteCalendarStore(SqliteCalendarRepository repository) : ICalendarStore
{
    /// <summary>Creates a store over the given factory, reporting rejections to <paramref name="onRejected"/>.</summary>
    public SqliteCalendarStore(SqliteConnectionFactory factory, Action<RecordRejection>? onRejected = null)
        : this(new SqliteCalendarRepository(factory, onRejected))
    {
    }

    public async Task<CalendarSnapshot> LoadAsync(LocalDate fromInclusive, LocalDate toInclusive, DateTimeZone zone, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (toInclusive < fromInclusive)
            throw new ArgumentException("The end date must not precede the start date.", nameof(toInclusive));

        // A local day is not 24 hours everywhere: the window is resolved through the calendar's zone so a
        // day with a DST transition still covers the whole day it names.
        var fromInstant = zone.AtStartOfDay(fromInclusive).ToInstant();
        var toInstant = zone.AtStartOfDay(toInclusive.PlusDays(1)).ToInstant();

        var timed = await repository.GetTimedEventsAsync(fromInstant, toInstant, ct).ConfigureAwait(false);
        var allDay = await repository.GetAllDayEventsAsync(fromInclusive, toInclusive, ct).ConfigureAwait(false);
        var calendars = await repository.GetCalendarsAsync(ct).ConfigureAwait(false);

        var rejected = new List<RecordRejection>(timed.Rejected.Count + allDay.Rejected.Count + calendars.Rejected.Count);
        rejected.AddRange(timed.Rejected);
        rejected.AddRange(allDay.Rejected);
        rejected.AddRange(calendars.Rejected);

        var events = new List<CalendarEvent>(timed.Items.Count + allDay.Items.Count);
        events.AddRange(timed.Items);
        events.AddRange(allDay.Items);
        events.Sort(static (a, b) => string.CompareOrdinal(a.Id.ToString(), b.Id.ToString()));

        return new CalendarSnapshot(events, rejected, calendars.Items);
    }

    public Task SaveAsync(CalendarEvent calendarEvent, CancellationToken ct = default) =>
        repository.UpsertEventAsync(calendarEvent, ct);

    public Task<bool> DeleteAsync(EventId id, Instant now, CancellationToken ct = default) =>
        repository.SoftDeleteAsync(id, now, ct);

    public Task<IReadOnlyList<TempoCalendar>> GetCalendarsAsync(CancellationToken ct = default) =>
        GetCalendarsCoreAsync(ct);

    public Task AddCalendarAsync(TempoCalendar calendar, CancellationToken ct = default) =>
        repository.AddCalendarAsync(calendar, ct);

    public Task<DatabaseScanReport> ScanAsync(CancellationToken ct = default) =>
        repository.ScanEventsAsync(ct);

    private async Task<IReadOnlyList<TempoCalendar>> GetCalendarsCoreAsync(CancellationToken ct)
    {
        var result = await repository.GetCalendarsAsync(ct).ConfigureAwait(false);
        return result.Items;
    }
}
