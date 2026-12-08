using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

public class CalendarMathTests
{
    [Fact]
    public void WeekStart_IsMonday()
    {
        Assert.Equal(new DateOnly(2026, 12, 7), CalendarMath.WeekStart(new DateOnly(2026, 12, 13))); // Sunday
        Assert.Equal(new DateOnly(2026, 12, 7), CalendarMath.WeekStart(new DateOnly(2026, 12, 7)));
    }

    [Fact]
    public void MonthCells_AreSixFullWeeksStartingMonday()
    {
        var cells = CalendarMath.MonthCells(new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 5));
        Assert.Equal(42, cells.Count);
        Assert.Equal(DayOfWeek.Monday, cells[0].Date.DayOfWeek);
        Assert.Equal(new DateOnly(2026, 11, 30), cells[0].Date);
        Assert.False(cells[0].InMonth);
        Assert.Equal(31, cells.Count(c => c.InMonth));
        Assert.Single(cells, c => c.IsToday);
    }

    [Fact]
    public void WeekDays_MarksTodayAndWeekend()
    {
        var days = CalendarMath.WeekDays(new DateOnly(2026, 12, 5), new DateTime(2026, 12, 5, 12, 0, 0));
        Assert.Equal(7, days.Count);
        Assert.Single(days, d => d.IsToday);
        Assert.Equal(2, days.Count(d => d.IsWeekend));
        Assert.Equal(12 * CalendarMath.HourHeight, days.Single(d => d.IsToday).NowOffset);
    }

    [Fact]
    public void Shift_MovesByViewUnit()
    {
        var d = CalendarAnchor.From(new DateOnly(2026, 1, 31));
        Assert.Equal(new DateOnly(2026, 2, 7), CalendarMath.Shift(d, CalendarViewMode.Week, 1).Date);
        Assert.Equal(new DateOnly(2026, 2, 28), CalendarMath.Shift(d, CalendarViewMode.Month, 1).Date);
        // The 31st is remembered, so the next month restores it rather than staying on the 28th.
        Assert.Equal(new DateOnly(2026, 3, 31), CalendarMath.Shift(CalendarMath.Shift(d, CalendarViewMode.Month, 1), CalendarViewMode.Month, 1).Date);
    }

    [Fact]
    public void MainViewModel_NextAndToday_UpdateRangeTitle()
    {
        var vm = new MainViewModel();
        var start = vm.RangeTitle;
        vm.NextCommand.Execute(null);
        Assert.NotEqual(start, vm.RangeTitle);
        vm.TodayCommand.Execute(null);
        Assert.Equal(start, vm.RangeTitle);
    }
}
