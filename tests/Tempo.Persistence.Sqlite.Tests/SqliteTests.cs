using NodaTime;
using Tempo.Application;
using Tempo.Domain;
using Tempo.Persistence.Sqlite;

namespace Tempo.Persistence.Sqlite.Tests;

public class MigrationTests
{
    [Fact]
    public async Task Migrate_AppliesInitialOnce_AndIsIdempotent()
    {
        using var fx = new SqliteFixture();
        var runner = new MigrationRunner(fx.Factory);
        var first = await runner.MigrateAsync();
        var second = await runner.MigrateAsync();
        Assert.Contains("0001_initial", first);
        Assert.Empty(second);
    }
}

public class NativeEngineTests
{
    [Fact]
    public async Task NativeSqlite_IsAtLeast_3_50_2()
    {
        // Regression guard for GHSA-2m69-gcr7-jv3q / CVE-2025-6965 (fixed in SQLite 3.50.2).
        using var fx = new SqliteFixture();
        await using var conn = await fx.Factory.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT sqlite_version()";
        var version = Version.Parse((string)(await cmd.ExecuteScalarAsync())!);
        Assert.True(version >= new Version(3, 50, 2), $"Native SQLite {version} is older than 3.50.2");
    }
}

public class RepositoryTests
{
    private static readonly DateTimeZone Perth = DateTimeZoneProviders.Tzdb["Australia/Perth"];

    [Fact]
    public async Task TimedEvent_RoundTripsWithZone()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);

        var s = new LocalDateTime(2026, 6, 1, 9, 0).InZoneStrictly(Perth);
        var e = new LocalDateTime(2026, 6, 1, 10, 0).InZoneStrictly(Perth);
        var ev = CalendarEvent.Create(cal.Id, "Standup", EventTiming.CreateTimed(s, e), Instant.FromUnixTimeSeconds(1_000));
        await repo.UpsertEventAsync(ev);

        var loaded = await repo.GetEventAsync(ev.Id);
        Assert.Empty(loaded.Rejected);
        var stored = Assert.Single(loaded.Items);
        var timed = Assert.IsType<EventTiming.Timed>(stored.Timing);
        Assert.Equal(s, timed.Start);
        Assert.Equal(e, timed.End);
        Assert.Equal("Standup", stored.Title);
    }

    [Fact]
    public async Task AllDayEvent_RoundTripsAsDateOnly()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("Home");
        await repo.AddCalendarAsync(cal);

        var timing = EventTiming.CreateAllDay(new LocalDate(2026, 12, 24), new LocalDate(2026, 12, 26));
        var ev = CalendarEvent.Create(cal.Id, "Holiday", timing, Instant.FromUnixTimeSeconds(1));
        await repo.UpsertEventAsync(ev);

        var loaded = await repo.GetEventAsync(ev.Id);
        Assert.Empty(loaded.Rejected);
        Assert.Equal(timing, Assert.Single(loaded.Items).Timing);
    }

    [Fact]
    public async Task RangeQueries_ReturnOnlyOverlappingEvents()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("C");
        await repo.AddCalendarAsync(cal);

        ZonedDateTime At(int day, int hour) => new LocalDateTime(2026, 6, day, hour, 0).InZoneStrictly(Perth);
        var inside = CalendarEvent.Create(cal.Id, "in", EventTiming.CreateTimed(At(2, 9), At(2, 10)), Instant.FromUnixTimeSeconds(1));
        var outside = CalendarEvent.Create(cal.Id, "out", EventTiming.CreateTimed(At(20, 9), At(20, 10)), Instant.FromUnixTimeSeconds(1));
        await repo.UpsertEventAsync(inside);
        await repo.UpsertEventAsync(outside);

        var from = At(1, 0).ToInstant();
        var to = At(10, 0).ToInstant();
        var result = await repo.GetTimedEventsAsync(from, to);
        Assert.Empty(result.Rejected);
        Assert.Equal("in", Assert.Single(result.Items).Title);
    }

    [Fact]
    public async Task Service_RenameEvent_PersistsNewRevision()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var svc = new CalendarService(repo, SystemClock.Instance);
        var cal = await svc.CreateCalendarAsync("C", "#0A84FF", "UTC");
        var timing = EventTiming.CreateAllDay(new LocalDate(2026, 1, 1), new LocalDate(2026, 1, 1));
        var ev = await svc.CreateEventAsync(cal.Id, "Old", timing);

        var renamed = await svc.RenameEventAsync(ev.Id, "New");
        var loaded = await repo.GetEventAsync(ev.Id);
        var stored = Assert.Single(loaded.Items);
        Assert.Equal("New", stored.Title);
        Assert.Equal(2, stored.Revision);
        Assert.Equal(renamed!.Revision, stored.Revision);
    }
}
