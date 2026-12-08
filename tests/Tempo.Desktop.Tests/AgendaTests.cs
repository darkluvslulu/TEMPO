using Avalonia.Input;
using Tempo.Desktop.Sample;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

public class AgendaTests
{
    private static EventItem Item(string title, DateOnly date, int startHour, bool allDay = false, string location = "") =>
        new(new SampleEvent(title, date, new TimeOnly(startHour, 0), new TimeOnly(startHour + 1, 0), allDay, 0, null, location), _ => { });

    private static readonly DateOnly Start = new(2031, 6, 2);

    [Fact]
    public void Groups_by_date_and_keeps_empty_days_in_order()
    {
        var items = new[]
        {
            Item("C", Start.AddDays(3), 9),
            Item("A", Start, 9),
            Item("B", Start, 14),
            Item("Outside", Start.AddDays(40), 9),
        };
        var days = Agenda.Build(items, Start, Start, days: 5);

        Assert.Equal(5, days.Count);
        Assert.Equal(Enumerable.Range(0, 5).Select(Start.AddDays), days.Select(d => d.Date));
        Assert.Equal(["A", "B"], days[0].Events.Select(e => e.Title));
        Assert.True(days[1].IsEmpty);
        Assert.Equal(["C"], days[3].Events.Select(e => e.Title));
        Assert.DoesNotContain(days, d => d.Events.Any(e => e.Title == "Outside"));
    }

    [Fact]
    public void Within_a_day_all_day_comes_first_then_by_time()
    {
        var items = new[]
        {
            Item("Late", Start, 16),
            Item("Early", Start, 8),
            Item("Holiday", Start, 0, allDay: true),
        };
        var day = Agenda.Build(items, Start, Start, days: 1)[0];
        Assert.Equal(["Holiday", "Early", "Late"], day.Events.Select(e => e.Title));
    }

    [Fact]
    public void Marks_today_only()
    {
        var days = Agenda.Build([], Start, Start.AddDays(1), days: 3);
        Assert.Equal([false, true, false], days.Select(d => d.IsToday));
    }

    [Fact]
    public void Agenda_page_covers_thirty_days_from_the_anchor_and_is_sorted()
    {
        var vm = new MainViewModel();
        vm.SelectView(CalendarViewMode.Agenda);
        var page = (CalendarPageViewModel)vm.CurrentPage;

        Assert.Equal(Agenda.Days, page.AgendaDays.Count);
        Assert.Equal(page.AgendaDays.Select(d => d.Date).OrderBy(d => d), page.AgendaDays.Select(d => d.Date));
        foreach (var d in page.AgendaDays)
        {
            Assert.All(d.Events, e => Assert.Equal(d.Date, e.Date));
            Assert.Equal(d.Events.OrderByDescending(e => e.IsAllDay).ThenBy(e => e.StartMinutes).Select(e => e.Title),
                d.Events.Select(e => e.Title));
        }
    }

    [Fact]
    public void Includes_new_events_with_location_and_navigates_to_day()
    {
        var vm = new MainViewModel();
        var date = new DateOnly(2031, 6, 10);
        vm.Editor.Open(date);
        vm.Editor.Title = "Agenda probe";
        vm.Editor.Location = "Room 5";
        vm.Editor.IsAllDay = true;
        vm.Editor.SaveCommand.Execute(null);

        vm.GoTo(date);
        vm.SelectView(CalendarViewMode.Agenda);
        var day = ((CalendarPageViewModel)vm.CurrentPage).AgendaDays[0];
        var ev = Assert.Single(day.Events, e => e.Title == "Agenda probe");
        Assert.True(ev.HasLocation);
        Assert.Equal("Room 5", ev.Location);

        vm.GoTo(date.AddDays(5));
        day = ((CalendarPageViewModel)vm.CurrentPage).AgendaDays[0];
        day.OpenDayCommand!.Execute(null);
        Assert.Equal(CalendarViewMode.Day, vm.Selected.Mode);
        Assert.Contains("June 15, 2031", vm.RangeTitle, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl5_opens_agenda_and_arrows_page_by_thirty_days()
    {
        var vm = new MainViewModel();
        var keys = new ShortcutDispatcher(vm);
        Assert.True(keys.Handle(Key.D5, KeyModifiers.Control, default));
        Assert.Equal(CalendarViewMode.Agenda, vm.Selected.Mode);
        var before = vm.RangeTitle;
        vm.Move(1);
        Assert.NotEqual(before, vm.RangeTitle);
    }
}
