using NodaTime;
using Tempo.Application;
using Tempo.Desktop.Sample;
using Tempo.Desktop.ViewModels;
using Tempo.Domain;

namespace Tempo.Desktop.State;

/// <summary>
/// The calendar's event store, backed by <see cref="ICalendarStore"/>. Reads a window of years around the
/// date being shown and keeps them in memory, so the views stay synchronous and the UI thread never waits on
/// disk. Writes go through the store in the background: the row the user just edited is already correct on
/// screen, and a failed write is reported rather than swallowed.
/// </summary>
public sealed class PersistentEventStore : IEventDraftStore
{
    /// <summary>How far either side of the visible year is read, so month and agenda navigation is instant.</summary>
    private const int WindowYears = 1;

    private readonly ICalendarStore _store;
    private readonly Func<Instant> _clock;
    private readonly Dictionary<Guid, CalendarEvent> _events = [];

    // Writes are queued onto one task chain, so they reach SQLite in the order the user made them and
    // FlushAsync can wait for everything outstanding. Nothing on the UI thread ever waits on this.
    private readonly object _queueGate = new();
    private (LocalDate From, LocalDate To)? _window;
    private Task _pending = Task.CompletedTask;

    public PersistentEventStore(ICalendarStore store, DateTimeZone? zone = null, Func<Instant>? clock = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        Zone = zone ?? DateTimeZoneProviders.Tzdb.GetSystemDefault();
        _clock = clock ?? (() => SystemClock.Instance.GetCurrentInstant());
    }

    /// <summary>The zone the UI's wall-clock times are interpreted in and stored as.</summary>
    public DateTimeZone Zone { get; }

    /// <summary>The calendars in the database; <see cref="CalendarCatalog.Empty"/> until initialised.</summary>
    public CalendarCatalog Catalog { get; private set; } = CalendarCatalog.Empty;

    /// <summary>Rows the repository refused to load, surfaced so a bad row is visible rather than silently absent.</summary>
    public IReadOnlyList<RecordRejection> Rejections { get; private set; } = [];

    public bool IsReady { get; private set; }

    /// <summary>Set when initialisation failed; the screen must say so rather than look like an empty calendar.</summary>
    public string? Failure { get; private set; }

    /// <summary>Raised with a human-readable message when a read or write fails.</summary>
    public event Action<string>? SaveFailed;

    /// <summary>Completes when every queued write has finished; for shutdown and tests, never for the UI.</summary>
    public Task FlushAsync()
    {
        lock (_queueGate)
        {
            return _pending;
        }
    }

    /// <summary>Loads the calendars, seeding the defaults the first time an installation runs.</summary>
    public async Task<bool> InitialiseAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var calendars = await _store.GetCalendarsAsync(cancellationToken).ConfigureAwait(false);
            if (calendars.Count == 0)
            {
                foreach (var seed in CalendarCatalog.Seed(Zone.Id))
                {
                    await _store.AddCalendarAsync(seed, cancellationToken).ConfigureAwait(false);
                }

                calendars = await _store.GetCalendarsAsync(cancellationToken).ConfigureAwait(false);
            }

            Catalog = new CalendarCatalog(calendars);
            IsReady = true;
            Failure = null;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Failure = $"Calendars could not be loaded: {ex.Message}";
            IsReady = false;
            return false;
        }
    }

    /// <summary>
    /// Ensures the events around <paramref name="date"/> are cached. Returns false when they could not be read;
    /// callers keep whatever is already cached rather than showing an empty calendar.
    /// </summary>
    public async Task<bool> EnsureLoadedAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        var from = new LocalDate(date.Year - WindowYears, 1, 1);
        var to = new LocalDate(date.Year + WindowYears, 12, 31);
        if (_window is { } loaded && loaded.From <= from && loaded.To >= to) return true;

        try
        {
            // Let queued writes land first: a read that overtook the user's own save would prune the row the
            // cache just added, and the screen would lose an event that is about to be written.
            await FlushAsync().ConfigureAwait(false);

            var snapshot = await _store.LoadAsync(from, to, Zone, cancellationToken).ConfigureAwait(false);

            // Replace the cached window with what the database now says; anything inside it that is gone was deleted.
            var seen = snapshot.Events.Select(e => e.Id.Value).ToHashSet();
            foreach (var (id, cached) in _events.ToList())
            {
                var day = DayOf(cached);
                if (day >= from && day <= to && !seen.Contains(id)) _events.Remove(id);
            }

            foreach (var calendarEvent in snapshot.Events) _events[calendarEvent.Id.Value] = calendarEvent;

            Rejections = snapshot.Rejected;
            _window = (from, to);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Rejections = [];
            SaveFailed?.Invoke($"Events could not be loaded: {ex.Message}");
            return false;
        }
    }

    public UserEvent? Find(Guid id) =>
        _events.TryGetValue(id, out var calendarEvent) ? ToDraft(calendarEvent) : null;

    public void Replace(UserEvent updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        var calendarEvent = ToDomain(updated);
        _events[calendarEvent.Id.Value] = calendarEvent;
        _ = PersistAsync(calendarEvent);
    }

    public bool Remove(Guid id)
    {
        if (!_events.Remove(id)) return false;
        _ = DeleteAsync(new EventId(id));
        return true;
    }

    public IReadOnlyList<SampleEvent> GetAll() =>
        _events.Values
            .OrderBy(StartInstant)
            .Select(e => EventProjection.First(e, PaletteFor(e)))
            .ToList();

    public IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly toInclusive)
    {
        var result = new List<SampleEvent>();
        foreach (var calendarEvent in _events.Values)
        {
            result.AddRange(EventProjection.Expand(calendarEvent, from, toInclusive, PaletteFor(calendarEvent)));
        }

        return result
            .OrderBy(e => e.Date)
            .ThenBy(e => e.IsAllDay ? TimeOnly.MinValue : e.Start)
            .ToList();
    }

    private Instant StartInstant(CalendarEvent calendarEvent) =>
        calendarEvent.Timing switch
        {
            EventTiming.AllDay allDay => Zone.AtStartOfDay(allDay.Start).ToInstant(),
            EventTiming.Timed timed => timed.Start.ToInstant(),
            _ => Instant.MinValue,
        };

    /// <summary>Queues a write behind the ones already outstanding and reports failure rather than swallowing it.</summary>
    private Task PersistAsync(CalendarEvent calendarEvent) =>
        Enqueue(async () =>
        {
            try
            {
                await _store.SaveAsync(calendarEvent, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                SaveFailed?.Invoke($"\"{calendarEvent.Title}\" could not be saved: {ex.Message}");
            }
        });

    private Task DeleteAsync(EventId id) =>
        Enqueue(async () =>
        {
            try
            {
                await _store.DeleteAsync(id, _clock(), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                SaveFailed?.Invoke($"An event could not be deleted: {ex.Message}");
            }
        });

    private Task Enqueue(Func<Task> operation)
    {
        lock (_queueGate)
        {
            _pending = _pending.ContinueWith(_ => operation(), CancellationToken.None,
                TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default).Unwrap();
            return _pending;
        }
    }

    private static LocalDate DayOf(CalendarEvent calendarEvent) =>
        calendarEvent.Timing switch
        {
            EventTiming.AllDay allDay => allDay.Start,
            EventTiming.Timed timed => timed.Start.Date,
            _ => new LocalDate(1, 1, 1),
        };

    private int PaletteFor(CalendarEvent calendarEvent) =>
        EventPalette.IndexOfHex(calendarEvent.ColorHex)
        ?? (Catalog.Find(calendarEvent.CalendarId) is { } calendar ? EventPalette.IndexOfHex(calendar.ColorHex) ?? 0 : 0);

    /// <summary>
    /// The editor draft as a domain event. A timed event is stored in the store's zone, so the wall clock the
    /// user typed is the wall clock that comes back; all-day events carry dates only.
    /// </summary>
    private CalendarEvent ToDomain(UserEvent draft)
    {
        var existing = _events.GetValueOrDefault(draft.Id);
        var calendar = Catalog.Find(draft.Calendar);

        EventTiming timing;
        if (draft.IsAllDay)
        {
            var start = new LocalDate(draft.Start.Year, draft.Start.Month, draft.Start.Day);
            var end = new LocalDate(draft.End.Year, draft.End.Month, draft.End.Day);
            timing = EventTiming.CreateAllDay(start, end < start ? start : end);
        }
        else
        {
            var start = LocalDateTime.FromDateTime(draft.Start);
            var end = LocalDateTime.FromDateTime(draft.End);
            if (end <= start) end = start.PlusHours(1);
            timing = EventTiming.CreateTimed(start, end, Zone);
        }

        return new CalendarEvent
        {
            Id = new EventId(draft.Id),
            Title = string.IsNullOrWhiteSpace(draft.Title) ? "Untitled event" : draft.Title.Trim(),
            CalendarId = calendar?.Id ?? existing?.CalendarId ?? CalendarId.New(),
            Timing = timing,
            Location = NullIfBlank(draft.Location),
            Notes = NullIfBlank(draft.Description),
            Reminder = draft.Reminder.MinutesBefore is { } minutes ? new EventReminder(minutes) : null,
            ColorHex = draft.ColorIndex is { } index ? EventPalette.HexFor(index) : existing?.ColorHex,
            CreatedAt = existing?.CreatedAt ?? _clock(),
            UpdatedAt = _clock(),
        };
    }

    private UserEvent ToDraft(CalendarEvent calendarEvent)
    {
        (DateTime start, DateTime end, bool allDay) = calendarEvent.Timing switch
        {
            EventTiming.AllDay a => (
                a.Start.ToDateTimeUnspecified(),
                a.EndInclusive.PlusDays(1).ToDateTimeUnspecified(),
                true),
            EventTiming.Timed t => (
                t.Start.ToDateTimeUnspecified(),
                t.End.ToDateTimeUnspecified(),
                false),
            _ => throw new ArgumentException("Unknown event timing.", nameof(calendarEvent)),
        };

        var calendar = Catalog.Find(calendarEvent.CalendarId);

        return new UserEvent(
            calendarEvent.Title,
            start,
            end,
            allDay,
            calendar is null
                ? new CalendarOption("Unknown calendar", 0)
                : new CalendarOption(calendar.Name, EventPalette.IndexOfHex(calendar.ColorHex) ?? 0),
            calendarEvent.Location ?? string.Empty,
            calendarEvent.Notes ?? string.Empty,
            ReminderOption.For(calendarEvent.Reminder?.MinutesBefore))
        {
            Id = calendarEvent.Id.Value,
            ColorIndex = EventPalette.IndexOfHex(calendarEvent.ColorHex),
        };
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
