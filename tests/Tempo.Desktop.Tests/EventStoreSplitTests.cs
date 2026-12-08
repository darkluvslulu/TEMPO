using Tempo.Desktop.State;

namespace Tempo.Desktop.Tests;

/// <summary>
/// P0 calendar correctness: the per-day splitter must agree with the all-day model in the domain.
/// An all-day event's end date is the last day it occupies and must never be dropped by a midnight rule.
/// </summary>
public class EventStoreSplitTests
{
    private static readonly CalendarOption Work = new("Work", 0);

    private static UserEvent Event(DateTime start, DateTime end, bool allDay = false, string title = "Event") =>
        new(title, start, end, allDay, Work, "", "", new ReminderOption("None", null));

    private static List<DateOnly> Days(InMemoryEventStore store, DateOnly from, DateOnly to) =>
        store.GetEvents(from, to).Select(e => e.Date).ToList();

    private static readonly DateOnly Jan1 = new(2026, 1, 1);

    [Fact]
    public void SingleDayAllDayEvent_OccupiesItsOneDay()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 5, 10), new DateTime(2026, 5, 10), allDay: true));

        var entries = store.GetEvents(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31));

        var only = Assert.Single(entries);
        Assert.Equal(new DateOnly(2026, 5, 10), only.Date);
        Assert.True(only.IsAllDay);
    }

    [Fact]
    public void TwoDayAllDayEvent_OccupiesBothDays()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 5, 10), new DateTime(2026, 5, 11), allDay: true));

        Assert.Equal([new DateOnly(2026, 5, 10), new DateOnly(2026, 5, 11)], Days(store, new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)));
    }

    [Fact]
    public void MonthSpanningAllDayEvent_KeepsItsFinalDay()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 1, 30), new DateTime(2026, 2, 2), allDay: true));

        var january = Days(store, Jan1, new DateOnly(2026, 1, 31));
        var february = Days(store, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28));

        Assert.Equal([new DateOnly(2026, 1, 30), new DateOnly(2026, 1, 31)], january);
        Assert.Equal([new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 2)], february);
    }

    [Fact]
    public void YearSpanningAllDayEvent_KeepsItsFinalDay()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 12, 30), new DateTime(2027, 1, 2), allDay: true));

        var december = Days(store, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        var january = Days(store, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31));

        Assert.Equal([new DateOnly(2026, 12, 30), new DateOnly(2026, 12, 31)], december);
        Assert.Equal([new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 2)], january);
    }

    [Fact]
    public void AllDayEventOutsideTheWindow_ProducesNothing()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 5, 10), new DateTime(2026, 5, 12), allDay: true));

        Assert.Empty(store.GetEvents(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30)));
    }

    [Fact]
    public void TimedEventEndingExactlyAtMidnight_BelongsToThePreviousDayOnly()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 6, 10, 22, 0, 0), new DateTime(2026, 6, 11)));

        var entries = store.GetEvents(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

        var only = Assert.Single(entries);
        Assert.Equal(new DateOnly(2026, 6, 10), only.Date);
        Assert.False(only.IsAllDay);
        Assert.Equal(new TimeOnly(22, 0), only.Start);
        Assert.Equal(new TimeOnly(23, 59), only.End);
    }

    [Fact]
    public void MidnightToMidnightTimedEvent_IsNotTreatedAsAllDay()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 6, 10), new DateTime(2026, 6, 11), allDay: false));

        var entries = store.GetEvents(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

        var only = Assert.Single(entries);
        Assert.False(only.IsAllDay);
        Assert.Equal(new DateOnly(2026, 6, 10), only.Date);
        Assert.Equal(TimeOnly.MinValue, only.Start);
        Assert.Equal(new TimeOnly(23, 59), only.End);
    }

    [Fact]
    public void TimedEventAcrossMidnight_IsSplitIntoConsecutiveDays()
    {
        var store = new InMemoryEventStore();
        store.Add(Event(new DateTime(2026, 6, 10, 22, 0, 0), new DateTime(2026, 6, 12, 2, 0, 0)));

        var entries = store.GetEvents(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30));

        Assert.Equal(3, entries.Count);
        Assert.Equal([new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 11), new DateOnly(2026, 6, 12)], entries.Select(e => e.Date).ToList());
        Assert.Equal(new TimeOnly(22, 0), entries[0].Start);
        Assert.Equal(new TimeOnly(23, 59), entries[0].End);
        Assert.Equal(TimeOnly.MinValue, entries[1].Start);
        Assert.Equal(new TimeOnly(2, 0), entries[2].End);
    }
}
