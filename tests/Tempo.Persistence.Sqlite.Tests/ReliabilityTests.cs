using Microsoft.Data.Sqlite;
using NodaTime;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>Connection-level reliability: lock behaviour and the settings that make contention survivable.</summary>
public class ReliabilityTests
{
    [Fact]
    public async Task Connections_SetBusyTimeoutAndWalJournal()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        await using var conn = await fx.Factory.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout; PRAGMA journal_mode;";
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.Equal(5000, r.GetInt32(0));
        Assert.True(await r.NextResultAsync());
        Assert.True(await r.ReadAsync());
        Assert.Equal("wal", r.GetString(0), ignoreCase: true);
    }

    [Fact]
    public async Task ReadSucceedsWhileAnotherConnectionHoldsTheWriteLock()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);
        var zone = DateTimeZoneProviders.Tzdb["UTC"];
        var start = new LocalDateTime(2026, 6, 1, 9, 0).InZoneStrictly(zone);
        await repo.UpsertEventAsync(CalendarEvent.Create(cal.Id, "committed", EventTiming.CreateTimed(start, start.PlusHours(1)), Instant.FromUnixTimeSeconds(1)));

        await using (var writer = await fx.Factory.OpenAsync())
        {
            await using var begin = writer.CreateCommand();
            begin.CommandText = "BEGIN IMMEDIATE; INSERT INTO calendars(id,name,color_hex,time_zone_id) VALUES('x','x','#000000','UTC');";
            await begin.ExecuteNonQueryAsync();

            // WAL: readers are not blocked by an in-flight write transaction.
            var during = await repo.GetTimedEventsAsync(Instant.FromUtc(2026, 6, 1, 0, 0), Instant.FromUtc(2026, 7, 1, 0, 0));
            Assert.True(during.IsComplete);
            Assert.Single(during.Items);

            await using var rollback = writer.CreateCommand();
            rollback.CommandText = "ROLLBACK;";
            await rollback.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task ForeignKeyViolation_SurfacesAsAnExceptionRatherThanSilentLoss()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var zone = DateTimeZoneProviders.Tzdb["UTC"];
        var start = new LocalDateTime(2026, 6, 1, 9, 0).InZoneStrictly(zone);
        var orphan = CalendarEvent.Create(CalendarId.New(), "orphan", EventTiming.CreateTimed(start, start.PlusHours(1)), Instant.FromUnixTimeSeconds(1));

        await Assert.ThrowsAsync<SqliteException>(() => repo.UpsertEventAsync(orphan));
    }
}
