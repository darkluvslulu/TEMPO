using Tempo.Desktop.ViewModels;
using Xunit;

namespace Tempo.Desktop.Tests;

public class YearTests
{
    private static readonly DateOnly Today = new(2026, 12, 6);

    [Fact]
    public void Builds_twelve_months_in_order_and_flags_current()
    {
        var months = YearCalendar.Build(2026, Today, new HashSet<DateOnly>());
        Assert.Equal(12, months.Count);
        Assert.Equal(Enumerable.Range(1, 12), months.Select(m => m.First.Month));
        Assert.Equal([12], months.Where(m => m.IsCurrent).Select(m => m.First.Month));
    }

    [Fact]
    public void Flags_today_and_event_days_only_inside_their_month()
    {
        var events = new HashSet<DateOnly> { new(2026, 3, 15) };
        var months = YearCalendar.Build(2026, Today, events);
        Assert.Single(months.SelectMany(m => m.Days), d => d.IsToday);
        Assert.Single(months.SelectMany(m => m.Days), d => d.HasEvents);
        Assert.All(months.SelectMany(m => m.Days).Where(d => !d.InMonth), d => Assert.False(d.HasEvents));
    }

    [Fact]
    public void Days_and_months_invoke_navigation_callbacks()
    {
        DateOnly? day = null, month = null;
        var months = YearCalendar.Build(2026, Today, new HashSet<DateOnly>(), d => day = d, m => month = m);
        months[1].OpenCommand!.Execute(null);
        months[1].Days.First(d => d.InMonth && d.Date.Day == 10).OpenCommand!.Execute(null);
        Assert.Equal(new DateOnly(2026, 2, 1), month);
        Assert.Equal(new DateOnly(2026, 2, 10), day);
        Assert.Null(months[1].Days.First(d => !d.InMonth).OpenCommand);
    }

    [Fact]
    public void Compact_titles_drop_the_year_and_stay_short()
    {
        var d = new DateOnly(2026, 11, 30);
        Assert.Equal("Nov 30 – Dec 6", CalendarMath.Title(d, CalendarViewMode.Week, true));
        Assert.Equal("Dec 7 – 13", CalendarMath.Title(new DateOnly(2026, 12, 9), CalendarViewMode.Week, true));
        Assert.DoesNotContain("2026", CalendarMath.Title(d, CalendarViewMode.Day, true), StringComparison.Ordinal);
        Assert.DoesNotContain("2026", CalendarMath.Title(d, CalendarViewMode.Agenda, true), StringComparison.Ordinal);
    }
}
