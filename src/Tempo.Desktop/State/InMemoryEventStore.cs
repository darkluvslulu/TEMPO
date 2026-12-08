using NodaTime;
using Tempo.Desktop.Sample;
using Tempo.Domain;

namespace Tempo.Desktop.State;

public sealed record CalendarOption(string Name, int Palette)
{
    public Avalonia.Media.IBrush Accent => ViewModels.EventPalette.Get(Palette).Accent;
}

public sealed record ReminderOption(string Label, int? MinutesBefore);

/// <summary>An event created in the running app. Lives in memory only; nothing is persisted or synced.</summary>
public sealed record UserEvent(
    string Title,
    DateTime Start,
    DateTime End,
    bool IsAllDay,
    CalendarOption Calendar,
    string Location,
    string Description,
    ReminderOption Reminder)
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>A colour chosen for this event alone; null means it follows its calendar.</summary>
    public int? ColorIndex { get; init; }

    public int Palette => ColorIndex ?? Calendar.Palette;
}

public sealed class InMemoryEventStore : ISampleEventSource
{
    private readonly List<UserEvent> _events = [];

    public IReadOnlyList<UserEvent> All => _events;

    public void Add(UserEvent e) => _events.Add(e);

    public UserEvent? Find(Guid id) => _events.FirstOrDefault(e => e.Id == id);

    public bool Remove(Guid id) => _events.RemoveAll(e => e.Id == id) > 0;

    public void Replace(UserEvent updated)
    {
        var i = _events.FindIndex(e => e.Id == updated.Id);
        if (i >= 0) _events[i] = updated; else _events.Add(updated);
    }

    // Multi-day events are split into one entry per visible day so Month and Week need no special cases.
    // An all-day event's end date is the last day it occupies (AllDaySpan), while a timed event ending
    // exactly at midnight belongs to the previous day and runs to that day's very end. The IsAllDay flag,
    // never the presence of a midnight timestamp, decides which rule applies.
    public IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly toInclusive)
    {
        var result = new List<SampleEvent>();
        var windowFrom = new LocalDate(from.Year, from.Month, from.Day);
        var windowTo = new LocalDate(toInclusive.Year, toInclusive.Month, toInclusive.Day);
        foreach (var e in _events)
        {
            var first = DateOnly.FromDateTime(e.Start);
            if (e.IsAllDay)
            {
                var lastDay = new LocalDate(e.End.Year, e.End.Month, e.End.Day);
                foreach (var day in AllDaySpan.Days(new LocalDate(first.Year, first.Month, first.Day), lastDay, windowFrom, windowTo))
                {
                    var d = new DateOnly(day.Year, day.Month, day.Day);
                    result.Add(new SampleEvent(e.Title, d, TimeOnly.MinValue, TimeOnly.MinValue, true, e.Palette, e.Id, e.Location, e.Description));
                }
                continue;
            }

            var last = DateOnly.FromDateTime(e.End);
            var endsAtMidnight = last > first && TimeOnly.FromDateTime(e.End) == TimeOnly.MinValue;
            if (endsAtMidnight) last = last.AddDays(-1);

            for (var d = first < from ? from : first; d <= last && d <= toInclusive; d = d.AddDays(1))
            {
                var start = d == first ? TimeOnly.FromDateTime(e.Start) : TimeOnly.MinValue;
                var end = d != last || endsAtMidnight ? new TimeOnly(23, 59) : TimeOnly.FromDateTime(e.End);
                result.Add(new SampleEvent(e.Title, d, start, end, false, e.Palette, e.Id, e.Location, e.Description));
            }
        }
        return result;
    }

    /// <summary>Every stored event once, on its first day, regardless of date. Used by search.</summary>
    public IReadOnlyList<SampleEvent> GetAll() => _events.Select(e =>
        new SampleEvent(e.Title, DateOnly.FromDateTime(e.Start),
            e.IsAllDay ? TimeOnly.MinValue : TimeOnly.FromDateTime(e.Start),
            e.IsAllDay ? TimeOnly.MinValue : TimeOnly.FromDateTime(e.End),
            e.IsAllDay, e.Palette, e.Id, e.Location, e.Description)).ToList();
}

public sealed class CompositeEventSource(params ISampleEventSource[] sources) : ISampleEventSource
{
    public IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly toInclusive) =>
        sources.SelectMany(s => s.GetEvents(from, toInclusive)).ToList();
}

/// <summary>Identifies a generated sample event. Samples have no ids, so a moved one is hidden by its content.</summary>
public sealed record SampleKey(string Title, DateOnly Date, int StartMinutes, int EndMinutes, bool IsAllDay, int Palette)
{
    public static SampleKey Of(SampleEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new SampleKey(e.Title, e.Date, (int)e.Start.ToTimeSpan().TotalMinutes, (int)e.End.ToTimeSpan().TotalMinutes, e.IsAllDay, e.Palette);
    }

    public static SampleKey Of(ViewModels.EventItem e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new SampleKey(e.Title, e.Date, e.StartMinutes, e.EndMinutes, e.IsAllDay, e.Palette);
    }
}

/// <summary>Sample data minus the events the user has since moved (which now live in the in-memory store).</summary>
public sealed class SuppressedSampleSource(ISampleEventSource inner, ISet<SampleKey> hidden) : ISampleEventSource
{
    public IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly toInclusive) =>
        hidden.Count == 0 ? inner.GetEvents(from, toInclusive) : inner.GetEvents(from, toInclusive).Where(e => !hidden.Contains(SampleKey.Of(e))).ToList();
}
