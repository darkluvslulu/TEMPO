using NodaTime;
using Tempo.Domain;

namespace Tempo.Domain.Tests;

/// <summary>
/// P0 calendar correctness: an all-day event runs from an inclusive start date to an inclusive end date.
/// The final day is part of the event and must survive storage, splitting and rendering.
/// </summary>
public class AllDayTests
{
    private static LocalDate D(int year, int month, int day) => new(year, month, day);

    [Theory]
    [InlineData(2026, 5, 10, 2026, 5, 10, 1)]   // single day
    [InlineData(2026, 5, 10, 2026, 5, 11, 2)]   // two days
    [InlineData(2026, 1, 30, 2026, 2, 2, 4)]    // spans a month boundary
    [InlineData(2026, 12, 30, 2027, 1, 2, 4)]   // spans a year boundary
    [InlineData(2028, 2, 28, 2028, 3, 1, 3)]    // spans leap day
    [InlineData(2026, 3, 1, 2026, 3, 31, 31)]   // whole month
    public void DayCount_CountsBothEnds(int sy, int sm, int sd, int ey, int em, int ed, int expected)
    {
        var timing = EventTiming.CreateAllDay(D(sy, sm, sd), D(ey, em, ed));

        Assert.Equal(expected, timing.DayCount);
        Assert.Equal(expected, AllDaySpan.DayCount(D(sy, sm, sd), D(ey, em, ed)));
    }

    [Fact]
    public void Days_IncludesEveryDayOnceFromStartToEndInclusive()
    {
        var days = AllDaySpan.Days(D(2026, 1, 30), D(2026, 2, 2)).ToArray();

        Assert.Equal([D(2026, 1, 30), D(2026, 1, 31), D(2026, 2, 1), D(2026, 2, 2)], days);
    }

    [Fact]
    public void Days_ClipsToTheVisibleWindowWithoutLosingTheFinalDay()
    {
        var days = AllDaySpan.Days(D(2026, 1, 30), D(2026, 2, 2), D(2026, 1, 31), D(2026, 2, 1)).ToArray();

        Assert.Equal([D(2026, 1, 31), D(2026, 2, 1)], days);
    }

    [Fact]
    public void Days_ReturnsNothingWhenTheWindowMissesTheEventEntirely()
    {
        Assert.Empty(AllDaySpan.Days(D(2026, 1, 30), D(2026, 2, 2), D(2026, 3, 1), D(2026, 3, 31)));
    }

    [Fact]
    public void CreatingAnAllDayEventWithAReversedRange_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => EventTiming.CreateAllDay(D(2026, 5, 10), D(2026, 5, 9)));
        Assert.Throws<ArgumentException>(() => AllDaySpan.DayCount(D(2026, 5, 10), D(2026, 5, 9)));
    }

    [Fact]
    public void AllDayTiming_CarriesNoTimeZoneAndNoInstant()
    {
        var timing = EventTiming.CreateAllDay(D(2026, 5, 10), D(2026, 5, 12));

        Assert.IsType<EventTiming.AllDay>(timing);
        Assert.Equal(D(2026, 5, 12), ((EventTiming.AllDay)timing).EndInclusive);
    }
}
