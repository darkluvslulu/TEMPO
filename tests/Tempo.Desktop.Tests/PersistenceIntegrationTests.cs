using NodaTime;
using Tempo.Desktop.State;
using Tempo.Desktop.ViewModels;
using Tempo.Persistence.Sqlite;

namespace Tempo.Desktop.Tests;

/// <summary>
/// The calendar screen over a real SQLite file: what the user creates is in the database, comes back after a
/// restart, and a database that cannot be opened says so instead of showing an empty calendar.
/// </summary>
public sealed class PersistenceIntegrationTests : IDisposable
{
    private static readonly DateTimeZone Perth = DateTimeZoneProviders.Tzdb["Australia/Perth"];
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tempo-ui-tests", Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "tempo.db");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leaked temp directory is not worth failing a test over.
        }
    }

    private async Task<(MainViewModel ViewModel, PersistentEventStore Store)> OpenAsync()
    {
        var store = new PersistentEventStore(new SqliteCalendarStore(new SqliteConnectionFactory(DatabasePath)), Perth);
        var viewModel = new MainViewModel(store, includeSamples: false);
        await viewModel.InitialiseAsync(DatabasePath);
        return (viewModel, store);
    }

    /// <summary>Every event chip the current page shows, whichever layout it is in.</summary>
    private static List<EventItem> Shown(MainViewModel vm)
    {
        if (vm.CurrentPage is not CalendarPageViewModel page) return [];
        return page.WeekDays.SelectMany(d => d.AllDay.Concat(d.Timed))
            .Concat(page.MonthCells.SelectMany(c => c.VisibleEvents))
            .Concat(page.AgendaDays.SelectMany(d => d.Events))
            .ToList();
    }

    private static void CreateEvent(MainViewModel vm, DateOnly day, string title, int startHour, bool allDay = false)
    {
        vm.GoTo(day);
        vm.Editor.Open(day);
        vm.Editor.Title = title;
        vm.Editor.IsAllDay = allDay;
        vm.Editor.StartDate = day.ToDateTime(TimeOnly.MinValue);
        vm.Editor.EndDate = day.ToDateTime(TimeOnly.MinValue);
        vm.Editor.StartTime = new TimeOnly(startHour, 0);
        vm.Editor.EndTime = new TimeOnly(startHour + 1, 0);
        vm.Editor.SaveCommand.Execute(null);
    }

    [Fact]
    public async Task An_event_created_in_the_editor_is_written_to_the_database()
    {
        var (vm, store) = await OpenAsync();
        var day = new DateOnly(2031, 3, 4);

        CreateEvent(vm, day, "Dentist", 9);
        await store.FlushAsync();

        var verify = new SqliteCalendarStore(new SqliteConnectionFactory(DatabasePath));
        var snapshot = await verify.LoadAsync(
            new LocalDate(2031, 3, 1), new LocalDate(2031, 3, 31), Perth);

        var stored = Assert.Single(snapshot.Events);
        Assert.Equal("Dentist", stored.Title);
        var timed = Assert.IsType<Tempo.Domain.EventTiming.Timed>(stored.Timing);
        Assert.Equal(new LocalDate(2031, 3, 4), timed.Start.Date);
        Assert.Equal(9, timed.Start.Hour);
        Assert.Equal(10, timed.End.Hour);
    }

    [Fact]
    public async Task An_event_survives_restarting_the_application()
    {
        var (first, firstStore) = await OpenAsync();
        var day = new DateOnly(2031, 5, 12);
        CreateEvent(first, day, "Flight to Sydney", 7);
        await firstStore.FlushAsync();

        var (second, _) = await OpenAsync();
        second.GoTo(day);
        await second.WhenLoadsCompleteAsync();

        var shown = Shown(second).ToList();
        Assert.Contains(shown, e => e.Title == "Flight to Sydney" && e.OwnerId is not null);
    }

    [Fact]
    public async Task An_all_day_event_occupies_every_day_it_names_and_no_extra_day()
    {
        var (vm, _) = await OpenAsync();
        var start = new DateOnly(2031, 7, 10);

        vm.GoTo(start);
        vm.Editor.Open(start);
        vm.Editor.Title = "Conference";
        vm.Editor.IsAllDay = true;
        vm.Editor.StartDate = start.ToDateTime(TimeOnly.MinValue);
        vm.Editor.EndDate = start.AddDays(2).ToDateTime(TimeOnly.MinValue);
        vm.Editor.SaveCommand.Execute(null);

        var days = Shown(vm).Where(e => e.Title == "Conference").Select(e => e.Date).Distinct().Count();
        Assert.Equal(3, days);
    }

    [Fact]
    public async Task Navigating_to_a_year_outside_the_loaded_window_still_finds_the_event()
    {
        var (vm, _) = await OpenAsync();
        var day = new DateOnly(2033, 2, 8);
        CreateEvent(vm, day, "Distant review", 14);

        // Start somewhere far away so the first load cannot have covered 2033.
        vm.GoTo(new DateOnly(2026, 1, 5));
        await vm.WhenLoadsCompleteAsync();

        vm.GoTo(day);
        await vm.WhenLoadsCompleteAsync();

        var shown = Shown(vm).ToList();
        Assert.Contains(shown, e => e.Title == "Distant review");
    }

    [Fact]
    public async Task Deleting_an_event_removes_it_from_storage_and_from_the_calendar()
    {
        var (vm, store) = await OpenAsync();
        var day = new DateOnly(2031, 9, 9);
        CreateEvent(vm, day, "Cancelled", 11);
        await store.FlushAsync();

        vm.GoTo(day);
        await vm.WhenLoadsCompleteAsync();
        var item = Shown(vm).Single(e => e.Title == "Cancelled");
        vm.RequestDelete(item);
        vm.Confirm.Accept();
        await store.FlushAsync();

        Assert.DoesNotContain(Shown(vm), e => e.Title == "Cancelled");

        var (restarted, _) = await OpenAsync();
        restarted.GoTo(day);
        await restarted.WhenLoadsCompleteAsync();
        Assert.DoesNotContain(Shown(restarted), e => e.Title == "Cancelled");
    }

    [Fact]
    public async Task An_unopenable_database_is_reported_rather_than_shown_as_an_empty_calendar()
    {
        // A directory where the file should be makes the database impossible to open.
        Directory.CreateDirectory(DatabasePath);
        var store = new PersistentEventStore(new SqliteCalendarStore(new SqliteConnectionFactory(DatabasePath)), Perth);
        var vm = new MainViewModel(store, includeSamples: false);

        await vm.InitialiseAsync(DatabasePath);

        Assert.False(vm.IsReady);
        Assert.True(vm.HasStatus);
        Assert.True(vm.StatusIsError);
        Assert.Contains("database", vm.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_default_calendars_are_created_once_and_reused()
    {
        var (first, _) = await OpenAsync();
        Assert.True(first.IsReady);
        Assert.Equal(4, first.CalendarCount);

        // A second start must find the calendars seeded by the first, not seed another set.
        var (second, _) = await OpenAsync();
        Assert.True(second.IsReady);
        Assert.Equal(4, second.CalendarCount);
    }
}
