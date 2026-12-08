using Tempo.Desktop.Sample;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

public class MiniCalendarTests
{
    private sealed class OneEvent(DateOnly date) : ISampleEventSource
    {
        public IReadOnlyList<SampleEvent> GetEvents(DateOnly from, DateOnly to) =>
            date >= from && date <= to ? [new SampleEvent("x", date, new TimeOnly(9, 0), new TimeOnly(10, 0), false, 0)] : [];
    }

    [Fact]
    public void Shows_42_monday_first_days_and_marks_selected_and_events()
    {
        var selected = new DateOnly(2026, 12, 5);
        var vm = new MiniCalendarViewModel(new OneEvent(new DateOnly(2026, 12, 9)), selected, _ => { });

        Assert.Equal(42, vm.Days.Count);
        Assert.Equal(DayOfWeek.Monday, vm.Days[0].Date.DayOfWeek);
        Assert.Equal(new DateOnly(2026, 11, 30), vm.Days[0].Date);
        Assert.Single(vm.Days, d => d.IsSelected);
        Assert.Equal(selected, vm.Days.Single(d => d.IsSelected).Date);
        Assert.Equal(new DateOnly(2026, 12, 9), vm.Days.Single(d => d.HasEvents).Date);
    }

    [Fact]
    public void Browsing_changes_month_and_picking_reports_the_date()
    {
        DateOnly? picked = null;
        var vm = new MiniCalendarViewModel(new OneEvent(default), new DateOnly(2026, 12, 5), d => picked = d);

        vm.NextCommand.Execute(null);
        Assert.Contains("2027", vm.Title, StringComparison.Ordinal);
        Assert.Equal(new DateOnly(2026, 12, 28), vm.Days[0].Date);

        vm.PickCommand.Execute(vm.Days[10]);
        Assert.Equal(vm.Days[10].Date, picked);
    }
}
