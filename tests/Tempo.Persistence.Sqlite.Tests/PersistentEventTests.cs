using NodaTime;
using Tempo.Domain;
using Tempo.Persistence.Sqlite;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>Behaviour of the stored event as the application now uses it: detail fields and soft deletion.</summary>
public class PersistentEventTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 6, 1, 0, 0);

    private static async Task<(SqliteCalendarRepository Repo, TempoCalendar Calendar)> SetupAsync(SqliteFixture fx)
    {
        var repo = await fx.CreateMigratedRepositoryAsync();
        var calendar = TempoCalendar.Create("Work", timeZoneId: "UTC");
        await repo.AddCalendarAsync(calendar);
        return (repo, calendar);
    }

    [Fact]
    public async Task ReminderAndColour_PersistThroughTheDatabase()
    {
        using var fx = new SqliteFixture();
        var (repo, calendar) = await SetupAsync(fx);

        var ev = CalendarEvent.Create(calendar.Id, "Review",
                EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 2)), Now)
            with
        { Reminder = new EventReminder(60), ColorHex = "#D98FA3", Notes = "agenda", Location = "Room 2" };
        await repo.UpsertEventAsync(ev);

        var loaded = Assert.Single((await repo.GetEventAsync(ev.Id)).Items);
        Assert.Equal(new EventReminder(60), loaded.Reminder);
        Assert.Equal("#D98FA3", loaded.ColorHex);
        Assert.Equal("agenda", loaded.Notes);
        Assert.Equal("Room 2", loaded.Location);
    }

    [Fact]
    public async Task SoftDeletedEvent_DisappearsFromRangeQueries_ButNotFromStorage()
    {
        using var fx = new SqliteFixture();
        var (repo, calendar) = await SetupAsync(fx);

        var day = EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 2));
        var ev = CalendarEvent.Create(calendar.Id, "Cancel me", day, Now);
        await repo.UpsertEventAsync(ev);

        Assert.True(await repo.SoftDeleteAsync(ev.Id, Now + Duration.FromHours(1)));

        var range = await repo.GetAllDayEventsAsync(new LocalDate(2026, 6, 1), new LocalDate(2026, 6, 3));
        Assert.Empty(range.Items);

        // The row is still there, which is what makes a deletion recoverable rather than final.
        var byId = Assert.Single((await repo.GetEventAsync(ev.Id)).Items);
        Assert.True(byId.IsDeleted);
        Assert.Equal(Now + Duration.FromHours(1), byId.DeletedAt);
        Assert.Equal(2, byId.Revision);

        var scan = await repo.ScanEventsAsync();
        Assert.Equal(1, scan.TotalRows);
        Assert.Empty(scan.Rejected);
    }

    [Fact]
    public async Task SoftDeletingTwice_ReportsFalseTheSecondTime()
    {
        using var fx = new SqliteFixture();
        var (repo, calendar) = await SetupAsync(fx);
        var ev = CalendarEvent.Create(calendar.Id, "Once",
            EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 2)), Now);
        await repo.UpsertEventAsync(ev);

        Assert.True(await repo.SoftDeleteAsync(ev.Id, Now));
        Assert.False(await repo.SoftDeleteAsync(ev.Id, Now));
    }

    [Fact]
    public async Task UpsertingAnEditedEvent_OverwritesInPlaceWithoutDuplicating()
    {
        using var fx = new SqliteFixture();
        var (repo, calendar) = await SetupAsync(fx);
        var ev = CalendarEvent.Create(calendar.Id, "First",
            EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 2)), Now);
        await repo.UpsertEventAsync(ev);

        var edited = ev.Edit(new EventEdit
        {
            Title = Change.To("Second"),
            Timing = Change.To<EventTiming>(EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 4)))
        }, Now + Duration.FromMinutes(1));
        await repo.UpsertEventAsync(edited);

        var loaded = Assert.Single((await repo.GetEventAsync(ev.Id)).Items);
        Assert.Equal("Second", loaded.Title);
        Assert.Equal(3, Assert.IsType<EventTiming.AllDay>(loaded.Timing).DayCount);
        Assert.Equal(1L, await RawRowWriter.ScalarAsync(fx.Factory, "SELECT COUNT(*) FROM events"));
    }

    [Fact]
    public async Task RepeatedStartup_AfterMigration_AppliesNothingAndKeepsData()
    {
        using var fx = new SqliteFixture();
        var (repo, calendar) = await SetupAsync(fx);
        var ev = CalendarEvent.Create(calendar.Id, "Persistent",
            EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 2)), Now);
        await repo.UpsertEventAsync(ev);

        var appliedOnSecondStart = await new MigrationRunner(fx.Factory).MigrateAsync();

        Assert.Empty(appliedOnSecondStart);
        Assert.Single((await repo.GetEventAsync(ev.Id)).Items);
    }
}
