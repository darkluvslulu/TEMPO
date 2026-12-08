using NodaTime;
using Tempo.Application;
using Tempo.Domain;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>
/// P0 data integrity: a malformed row must never hide valid events, must never be altered by a read,
/// and must be reported with an identifier and a reason a maintainer can act on.
/// </summary>
public class CorruptRecordTests
{
    private static readonly Instant Epoch = Instant.FromUnixTimeSeconds(1_000);

    private static async Task<(SqliteFixture Fixture, SqliteCalendarRepository Repo, TempoCalendar Calendar)> SetupAsync()
    {
        var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);
        return (fx, repo, cal);
    }

    private static async Task<CalendarEvent> AddValidTimedAsync(SqliteCalendarRepository repo, TempoCalendar cal, string title, int day)
    {
        var zone = DateTimeZoneProviders.Tzdb["UTC"];
        var start = new LocalDateTime(2026, 6, day, 9, 0).InZoneStrictly(zone);
        var ev = CalendarEvent.Create(cal.Id, title, EventTiming.CreateTimed(start, start.PlusHours(1)), Epoch);
        await repo.UpsertEventAsync(ev);
        return ev;
    }

    private static Instant JuneFrom => Instant.FromUtc(2026, 6, 1, 0, 0);
    private static Instant JuneTo => Instant.FromUtc(2026, 7, 1, 0, 0);

    [Fact]
    public async Task ValidDatabase_ReturnsEveryEventWithoutRejections()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        await AddValidTimedAsync(repo, cal, "a", 1);
        await AddValidTimedAsync(repo, cal, "b", 2);

        var result = await repo.GetTimedEventsAsync(JuneFrom, JuneTo);

        Assert.True(result.IsComplete);
        Assert.Equal(2, result.Items.Count);
        Assert.Empty(result.Rejected);
    }

    [Fact]
    public async Task OneUnknownTimeZone_LeavesValidEventsVisible()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        await AddValidTimedAsync(repo, cal, "a", 1);
        await AddValidTimedAsync(repo, cal, "b", 2);
        var badId = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: "Mars/Olympus");

        var result = await repo.GetTimedEventsAsync(JuneFrom, JuneTo);

        Assert.False(result.IsComplete);
        Assert.Equal(2, result.Items.Count);
        var rejection = Assert.Single(result.Rejected);
        Assert.Equal(RecordRejectionReason.UnknownTimeZone, rejection.Reason);
        Assert.Equal(badId, rejection.RecordId);
        Assert.Contains("Mars/Olympus", rejection.Detail, StringComparison.Ordinal);
        Assert.Equal("events", rejection.Table);
    }

    [Fact]
    public async Task NonIsoDate_IsRejectedAndValidAllDayEventsSurvive()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        var good = CalendarEvent.Create(cal.Id, "holiday", EventTiming.CreateAllDay(new LocalDate(2026, 12, 24), new LocalDate(2026, 12, 26)), Epoch);
        await repo.UpsertEventAsync(good);
        await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timingKind: 1, startDate: "2026-1-1", endDate: "2026-12-26");

        var result = await repo.GetAllDayEventsAsync(new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 31));

        Assert.Single(result.Items);
        var rejection = Assert.Single(result.Rejected);
        Assert.Equal(RecordRejectionReason.InvalidDate, rejection.Reason);
        Assert.Contains("2026-1-1", rejection.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReversedAllDayRange_IsRejectedAndValidAllDayEventsSurvive()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        var good = CalendarEvent.Create(cal.Id, "holiday", EventTiming.CreateAllDay(new LocalDate(2026, 12, 24), new LocalDate(2026, 12, 24)), Epoch);
        await repo.UpsertEventAsync(good);
        await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timingKind: 1, startDate: "2026-12-24", endDate: "2026-12-20");

        var result = await repo.GetAllDayEventsAsync(new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 31));

        Assert.Single(result.Items);
        Assert.Equal(RecordRejectionReason.InvalidAllDayRange, Assert.Single(result.Rejected).Reason);
    }

    [Fact]
    public async Task EmptyRange_ReturnsNoItemsAndNoRejections()
    {
        var (fx, repo, _) = await SetupAsync();
        using var _f = fx;

        var timed = await repo.GetTimedEventsAsync(Instant.FromUtc(2030, 1, 1, 0, 0), Instant.FromUtc(2030, 2, 1, 0, 0));
        var allDay = await repo.GetAllDayEventsAsync(new LocalDate(2030, 1, 1), new LocalDate(2030, 1, 31));

        Assert.Empty(timed.Items);
        Assert.Empty(timed.Rejected);
        Assert.Empty(allDay.Items);
        Assert.Empty(allDay.Rejected);
    }

    [Fact]
    public async Task SeveralDifferentFaults_AreEachReportedWithTheirOwnReason()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        await AddValidTimedAsync(repo, cal, "valid", 5);

        var unknownZone = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: "Nowhere/Special");
        var badDate = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timingKind: 1, startDate: "not-a-date", endDate: "2026-12-26");
        var reversed = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timingKind: 1, startDate: "2026-12-26", endDate: "2026-12-24");
        var unknownKind = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timingKind: 7, ignoreCheckConstraints: true);
        var badId = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, id: "not-a-guid");

        var timed = await repo.GetTimedEventsAsync(JuneFrom, JuneTo);
        var allDay = await repo.GetAllDayEventsAsync(new LocalDate(2026, 1, 1), new LocalDate(2026, 12, 31));

        Assert.Single(timed.Items);
        Assert.Equal("valid", timed.Items[0].Title);
        Assert.Equal(2, timed.Rejected.Count);

        // A row whose timing_kind is neither 0 nor 1 belongs to no range query, so only the full scan sees it.
        var scan = await repo.ScanEventsAsync();
        Assert.Contains(scan.Rejected, r => r.RecordId == unknownKind);

        var all = timed.Rejected.Concat(allDay.Rejected).Concat(scan.Rejected).DistinctBy(r => r.RecordId).ToDictionary(r => r.RecordId);
        Assert.Equal(RecordRejectionReason.UnknownTimeZone, all[unknownZone].Reason);
        Assert.Equal(RecordRejectionReason.InvalidDate, all[badDate].Reason);
        Assert.Equal(RecordRejectionReason.InvalidAllDayRange, all[reversed].Reason);
        Assert.Equal(RecordRejectionReason.UnknownTimingKind, all[unknownKind].Reason);
        Assert.Equal(RecordRejectionReason.MalformedIdentifier, all["not-a-guid"].Reason);
    }

    [Fact]
    public async Task MissingTimedColumns_AreReportedAsMissingFields()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: null);

        var result = await repo.GetTimedEventsAsync(JuneFrom, JuneTo);

        Assert.Empty(result.Items);
        Assert.Equal(RecordRejectionReason.MissingField, Assert.Single(result.Rejected).Reason);
    }

    [Fact]
    public async Task ReadingDoesNotModifyRejectedRows()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: "Mars/Olympus");
        var before = await DumpAsync(fx);

        await repo.GetTimedEventsAsync(JuneFrom, JuneTo);
        await repo.ScanEventsAsync();

        Assert.Equal(before, await DumpAsync(fx));
    }

    [Fact]
    public async Task CorrectingTheFault_MakesTheEventVisibleWithoutRestart()
    {
        var (fx, repo, cal) = await SetupAsync();
        using var keep = fx;
        var badId = await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: "Mars/Olympus");
        Assert.Single((await repo.GetTimedEventsAsync(JuneFrom, JuneTo)).Rejected);

        await RawRowWriter.ExecuteAsync(fx.Factory, $"UPDATE events SET tz_id = 'UTC' WHERE id = '{badId}'");

        var corrected = await repo.GetTimedEventsAsync(JuneFrom, JuneTo);
        Assert.True(corrected.IsComplete);
        Assert.Equal(Guid.Parse(badId), Assert.Single(corrected.Items).Id.Value);
    }

    [Fact]
    public async Task RejectionCallback_ReceivesEveryRejection()
    {
        using var fx = new SqliteFixture();
        var seen = new List<RecordRejection>();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        var repo = new SqliteCalendarRepository(fx.Factory, seen.Add);
        var cal = TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);
        await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: "Mars/Olympus");

        await repo.GetTimedEventsAsync(JuneFrom, JuneTo);

        Assert.Equal(RecordRejectionReason.UnknownTimeZone, Assert.Single(seen).Reason);
    }

    [Fact]
    public async Task Scan_ReportsTotalsWithoutMaterialisingEvents()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);
        await AddValidTimedAsync(repo, cal, "a", 1);
        await RawRowWriter.InsertEventAsync(fx.Factory, cal.Id.Value, timeZoneId: "Mars/Olympus");

        var report = await repo.ScanEventsAsync();

        Assert.Equal(2, report.TotalRows);
        Assert.Equal(1, report.ValidRows);
        Assert.Single(report.Rejected);
    }

    [Fact]
    public async Task LargeRange_ReturnsEveryValidEvent()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);
        var zone = DateTimeZoneProviders.Tzdb["UTC"];
        for (var i = 0; i < 2_000; i++)
        {
            var start = new LocalDateTime(2026, 1, 1, 0, 0).InZoneStrictly(zone).PlusMinutes(i * 7);
            await repo.UpsertEventAsync(CalendarEvent.Create(cal.Id, "e" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), EventTiming.CreateTimed(start, start.PlusMinutes(5)), Epoch));
        }

        var result = await repo.GetTimedEventsAsync(Instant.FromUtc(2026, 1, 1, 0, 0), Instant.FromUtc(2026, 12, 31, 0, 0));

        Assert.True(result.IsComplete);
        Assert.Equal(2_000, result.Items.Count);
    }

    [Fact]
    public async Task CancellationDuringRead_IsNotSwallowed()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repo.GetTimedEventsAsync(JuneFrom, JuneTo, cts.Token));
    }

    [Fact]
    public async Task EmptyDatabase_IsCompleteAndEmpty()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();

        var report = await repo.ScanEventsAsync();

        Assert.Equal(0, report.TotalRows);
        Assert.True(report.IsComplete);
    }

    private static async Task<string> DumpAsync(SqliteFixture fx)
    {
        await using var conn = await fx.Factory.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT group_concat(quote(id) || '|' || coalesce(quote(tz_id),'') || '|' || coalesce(quote(start_date),'') || '|' || coalesce(quote(end_date),''), ';') FROM events";
        return (string)(await cmd.ExecuteScalarAsync())!;
    }
}
