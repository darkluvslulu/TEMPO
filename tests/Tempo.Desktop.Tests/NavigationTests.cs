using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

public class NavigationTests
{
    [Fact]
    public void StartsOnMonth()
    {
        var vm = new MainViewModel();
        Assert.Equal(CalendarViewMode.Month, vm.Selected.Mode);
        Assert.Equal(CalendarViewMode.Month, ((CalendarPageViewModel)vm.CurrentPage).Mode);
    }

    [Fact]
    public void SelectingItem_ChangesPageAndRaisesNotification()
    {
        var vm = new MainViewModel();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.Selected = vm.Items.Single(i => i.Mode == CalendarViewMode.Week);

        Assert.Equal(CalendarViewMode.Week, ((CalendarPageViewModel)vm.CurrentPage).Mode);
        Assert.Contains(nameof(MainViewModel.CurrentPage), raised);
    }

    [Fact]
    public void SelectingNull_IsIgnored()
    {
        var vm = new MainViewModel();
        var before = vm.Selected;
        vm.Selected = null!;
        Assert.Same(before, vm.Selected);
    }
}

/// <summary>
/// The weekday header row and hour gutter are the same on every page, so they are computed once per view
/// model and reused. These tests pin that they stay stable rather than being rebuilt on every read.
/// </summary>
public class PageSharedDataTests
{
    private static CalendarPageViewModel Page(CalendarViewMode mode) =>
        new(mode, new DateOnly(2026, 6, 15), new DateTime(2026, 6, 15, 12, 0, 0));

    [Theory]
    [InlineData(CalendarViewMode.Day)]
    [InlineData(CalendarViewMode.Week)]
    [InlineData(CalendarViewMode.Month)]
    [InlineData(CalendarViewMode.Year)]
    [InlineData(CalendarViewMode.Agenda)]
    public void WeekdayHeaders_AreCorrectAndCached(CalendarViewMode mode)
    {
        var page = Page(mode);
        var headers = page.WeekdayHeaders;

        Assert.Equal(7, headers.Count);
        Assert.Same(headers, page.WeekdayHeaders);
        Assert.Equal(headers[0], headers[0].ToUpperInvariant());
    }

    [Theory]
    [InlineData(CalendarViewMode.Day)]
    [InlineData(CalendarViewMode.Week)]
    public void Hours_CoverTheDayAndAreCached(CalendarViewMode mode)
    {
        var page = Page(mode);
        var hours = page.Hours;

        Assert.Equal(24, hours.Count);
        Assert.Same(hours, page.Hours);
        Assert.Equal("", hours[0]);
    }
}
