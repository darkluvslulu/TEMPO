using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

/// <summary>
/// Paging a calendar must be reversible. These tests pin that for every view mode, over the dates where a
/// naive AddMonths/AddYears loses information: month ends, leap days and year boundaries.
/// </summary>
public class NavigationRoundTripTests
{
    private static readonly CalendarViewMode[] AllModes =
        [CalendarViewMode.Day, CalendarViewMode.Week, CalendarViewMode.Month, CalendarViewMode.Year, CalendarViewMode.Agenda];

    /// <summary>Dates chosen because a shorter following unit would clamp them.</summary>
    public static TheoryData<string> TrickyDates => new()
    {
        "2026-01-31", // 31 → February
        "2026-03-31", // 31 → April
        "2026-05-31", // 31 → June
        "2026-08-31", // 31 → September
        "2026-12-31", // year boundary
        "2026-02-28", // end of a short month
        "2028-02-29", // leap day
        "2027-12-01", // start of December
        "2026-01-01", // start of year
        "2026-04-30", // 30 → 31-day month
        "2026-11-30", // 30 → December
        "2024-02-29", // leap day in a leap year that is also a century exception neighbour
    };

    [Fact]
    public void Shift_MovesByViewUnit()
    {
        var jan31 = CalendarAnchor.From(new DateOnly(2026, 1, 31));

        Assert.Equal(new DateOnly(2026, 2, 1), CalendarMath.Shift(jan31, CalendarViewMode.Day, 1).Date);
        Assert.Equal(new DateOnly(2026, 2, 7), CalendarMath.Shift(jan31, CalendarViewMode.Week, 1).Date);
        Assert.Equal(new DateOnly(2026, 2, 28), CalendarMath.Shift(jan31, CalendarViewMode.Month, 1).Date);
        Assert.Equal(new DateOnly(2027, 1, 31), CalendarMath.Shift(jan31, CalendarViewMode.Year, 1).Date);
        Assert.Equal(new DateOnly(2026, 3, 2), CalendarMath.Shift(jan31, CalendarViewMode.Agenda, 1).Date);
    }

    [Fact]
    public void MonthEnd_KeepsTheChosenDayWhenTheNextMonthIsShorter()
    {
        var jan31 = CalendarAnchor.From(new DateOnly(2026, 1, 31));

        var feb = CalendarMath.Shift(jan31, CalendarViewMode.Month, 1);
        Assert.Equal(new DateOnly(2026, 2, 28), feb.Date);
        Assert.Equal(31, feb.Day); // the intent survives, even though February has no 31st

        Assert.Equal(new DateOnly(2026, 3, 31), CalendarMath.Shift(feb, CalendarViewMode.Month, 1).Date);
        Assert.Equal(new DateOnly(2026, 1, 31), CalendarMath.Shift(feb, CalendarViewMode.Month, -1).Date);
    }

    [Fact]
    public void MonthEnd_AprilAndJuneAlsoReturn()
    {
        foreach (var start in new[] { new DateOnly(2026, 3, 31), new DateOnly(2026, 5, 31), new DateOnly(2026, 8, 31) })
        {
            var anchor = CalendarAnchor.From(start);
            var next = CalendarMath.Shift(anchor, CalendarViewMode.Month, 1);
            Assert.Equal(start, CalendarMath.Shift(next, CalendarViewMode.Month, -1).Date);
        }
    }

    [Fact]
    public void MonthPaging_CrossesYearBoundariesBothWays()
    {
        var dec = CalendarAnchor.From(new DateOnly(2026, 12, 31));

        var jan = CalendarMath.Shift(dec, CalendarViewMode.Month, 1);
        Assert.Equal(new DateOnly(2027, 1, 31), jan.Date);
        Assert.Equal(2027, jan.Year);
        Assert.Equal(1, jan.Month);

        Assert.Equal(new DateOnly(2026, 12, 31), CalendarMath.Shift(jan, CalendarViewMode.Month, -1).Date);
        Assert.Equal(new DateOnly(2026, 11, 30), CalendarMath.Shift(dec, CalendarViewMode.Month, -1).Date);
    }

    [Fact]
    public void YearPaging_LeapDayReturnsAfterAPassThroughANonLeapYear()
    {
        var leap = CalendarAnchor.From(new DateOnly(2028, 2, 29));

        var next = CalendarMath.Shift(leap, CalendarViewMode.Year, 1);
        Assert.Equal(new DateOnly(2029, 2, 28), next.Date);

        Assert.Equal(new DateOnly(2028, 2, 29), CalendarMath.Shift(next, CalendarViewMode.Year, -1).Date);
    }

    [Theory]
    [MemberData(nameof(TrickyDates))]
    public void EveryView_NextThenPrevious_ReturnsToTheSameDate(string iso)
    {
        var date = DateOnly.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);
        var anchor = CalendarAnchor.From(date);

        foreach (var mode in AllModes)
        {
            var forward = CalendarMath.Shift(anchor, mode, 1);
            var back = CalendarMath.Shift(forward, mode, -1);
            Assert.Equal(date, back.Date);
        }
    }

    [Theory]
    [MemberData(nameof(TrickyDates))]
    public void EveryView_PreviousThenNext_ReturnsToTheSameDate(string iso)
    {
        var date = DateOnly.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);
        var anchor = CalendarAnchor.From(date);

        foreach (var mode in AllModes)
            Assert.Equal(date, CalendarMath.Shift(CalendarMath.Shift(anchor, mode, -1), mode, 1).Date);
    }

    [Theory]
    [MemberData(nameof(TrickyDates))]
    public void RepeatedPaging_DoesNotDrift(string iso)
    {
        var date = DateOnly.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);

        foreach (var mode in AllModes)
        {
            var anchor = CalendarAnchor.From(date);
            for (var i = 0; i < 25; i++) anchor = CalendarMath.Shift(anchor, mode, 1);
            for (var i = 0; i < 25; i++) anchor = CalendarMath.Shift(anchor, mode, -1);
            Assert.Equal(date, anchor.Date);
        }
    }

    [Fact]
    public void TwoYearsOfMonthPaging_ReturnsToTheSameDate()
    {
        var date = new DateOnly(2026, 3, 31);
        var anchor = CalendarAnchor.From(date);

        for (var i = 0; i < 24; i++) anchor = CalendarMath.Shift(anchor, CalendarViewMode.Month, 1);
        Assert.Equal(new DateOnly(2028, 3, 31), anchor.Date);

        for (var i = 0; i < 24; i++) anchor = CalendarMath.Shift(anchor, CalendarViewMode.Month, -1);
        Assert.Equal(date, anchor.Date);
    }

    [Fact]
    public void EightYearsOfYearPaging_ReturnsToTheLeapDay()
    {
        var date = new DateOnly(2028, 2, 29);
        var anchor = CalendarAnchor.From(date);

        for (var i = 0; i < 8; i++) anchor = CalendarMath.Shift(anchor, CalendarViewMode.Year, 1);
        Assert.Equal(new DateOnly(2036, 2, 29), anchor.Date);

        for (var i = 0; i < 8; i++) anchor = CalendarMath.Shift(anchor, CalendarViewMode.Year, -1);
        Assert.Equal(date, anchor.Date);
    }

    [Fact]
    public void Anchor_ClampsTheDisplayedDateWithoutLosingTheIntent()
    {
        var april = new CalendarAnchor(2026, 4, 31);

        Assert.Equal(new DateOnly(2026, 4, 30), april.Date);
        Assert.Equal(31, april.Day);
        Assert.Equal(new DateOnly(2026, 3, 31), CalendarMath.Shift(april, CalendarViewMode.Month, -1).Date);
    }
}

/// <summary>Behaviour through the view model, which is what the toolbar buttons actually drive.</summary>
public class MainViewModelNavigationTests
{
    private static MainViewModel At(DateOnly date, CalendarViewMode mode)
    {
        var vm = new MainViewModel();
        vm.SelectView(mode);
        vm.GoTo(date);
        return vm;
    }

    public static TheoryData<string> Views => new() { "Day", "Week", "Month", "Year", "Agenda" };

    [Theory]
    [MemberData(nameof(Views))]
    public void NextThenPrevious_RestoresTheDateAndTitle(string view)
    {
        var mode = Enum.Parse<CalendarViewMode>(view);
        var vm = At(new DateOnly(2026, 3, 31), mode);
        var title = vm.RangeTitle;
        var selected = vm.SelectedDate;

        vm.NextCommand.Execute(null);
        vm.PreviousCommand.Execute(null);

        Assert.Equal(selected, vm.SelectedDate);
        Assert.Equal(title, vm.RangeTitle);
    }

    [Fact]
    public void MonthView_ShowsTheEndOfAprilButRemembersTheThirtyFirst()
    {
        var vm = At(new DateOnly(2026, 3, 31), CalendarViewMode.Month);

        vm.NextCommand.Execute(null);
        Assert.Equal(new DateOnly(2026, 4, 30), vm.SelectedDate);

        vm.PreviousCommand.Execute(null);
        Assert.Equal(new DateOnly(2026, 3, 31), vm.SelectedDate);
    }

    [Fact]
    public void YearView_LeapDaySurvivesPaging()
    {
        var vm = At(new DateOnly(2028, 2, 29), CalendarViewMode.Year);

        vm.NextCommand.Execute(null);
        Assert.Equal(new DateOnly(2029, 2, 28), vm.SelectedDate);

        vm.PreviousCommand.Execute(null);
        Assert.Equal(new DateOnly(2028, 2, 29), vm.SelectedDate);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void SelectingAView_DoesNotChangeTheUnderlyingDate(string view)
    {
        var mode = Enum.Parse<CalendarViewMode>(view);
        var vm = At(new DateOnly(2026, 3, 31), CalendarViewMode.Month);

        vm.SelectView(mode);
        Assert.Equal(new DateOnly(2026, 3, 31), vm.SelectedDate);

        vm.SelectView(CalendarViewMode.Month);
        Assert.Equal(new DateOnly(2026, 3, 31), vm.SelectedDate);
    }

    [Fact]
    public void SwitchingViews_DoesNotResetMonthPagingIntent()
    {
        var vm = At(new DateOnly(2026, 1, 31), CalendarViewMode.Month);
        vm.NextCommand.Execute(null); // February, showing the 28th

        vm.SelectView(CalendarViewMode.Week);
        vm.SelectView(CalendarViewMode.Month);
        vm.NextCommand.Execute(null); // March; the 31st is still the intended day

        Assert.Equal(new DateOnly(2026, 3, 31), vm.SelectedDate);
    }

    [Fact]
    public void Today_ResetsPagingAndSelection()
    {
        var vm = At(new DateOnly(2026, 3, 31), CalendarViewMode.Month);
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);

        vm.TodayCommand.Execute(null);

        Assert.Equal(DateOnly.FromDateTime(DateTime.Today), vm.SelectedDate);
    }

    [Fact]
    public void ExplicitDateChoice_ReplacesTheStoredIntent()
    {
        var vm = At(new DateOnly(2026, 1, 31), CalendarViewMode.Month);
        vm.GoTo(new DateOnly(2026, 4, 30));

        vm.NextCommand.Execute(null);
        Assert.Equal(new DateOnly(2026, 5, 30), vm.SelectedDate); // 30 is now the chosen day, not 31
    }
}
