using NodaTime;
using Tempo.Domain;
using Tempo.Persistence.Sqlite;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>
/// Recovery is the operation most capable of destroying data, so these tests check the refusals first.
/// Each one asserts that the live database is still intact after the attempt.
/// </summary>
public class RecoveryTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 6, 1, 0, 0);

    private static async Task<CalendarEvent> AddEventAsync(SqliteFixture fx, string title, Instant? at = null)
    {
        var repo = new SqliteCalendarRepository(fx.Factory);
        var calendars = await repo.GetCalendarsAsync();
        var calendar = calendars.Items.Count > 0 ? calendars.Items[0] : null;
        if (calendar is null)
        {
            calendar = TempoCalendar.Create("Work");
            await repo.AddCalendarAsync(calendar);
        }

        var ev = CalendarEvent.Create(calendar.Id, title,
            EventTiming.CreateAllDay(new LocalDate(2026, 6, 2), new LocalDate(2026, 6, 2)), at ?? Now);
        await repo.UpsertEventAsync(ev);
        return ev;
    }

    private static SqliteBackupService BackupsIn(SqliteFixture fx) =>
        new(Path.Combine(Path.GetDirectoryName(fx.Factory.DatabasePath)!, "backups"));

    [Fact]
    public async Task Restore_BringsBackTheBackedUpData_AndPreservesThePreviousDatabase()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        var kept = await AddEventAsync(fx, "Before backup");

        var backup = await BackupsIn(fx).CreateAsync(fx.Factory.DatabasePath, "0002", "pre-restore");
        Assert.NotNull(backup);

        // Data written after the backup would be lost by a restore; the guard makes that explicit.
        var later = await AddEventAsync(fx, "After backup", Now + Duration.FromHours(2));

        var recovery = new DatabaseRecovery(fx.Factory.DatabasePath, BackupsIn(fx));
        var ex = await Assert.ThrowsAsync<RecoveryException>(() => recovery.RestoreAsync(backup!.Path));
        Assert.Equal(RecoveryRefusal.WouldDiscardNewerData, ex.Refusal);

        var result = await recovery.RestoreAsync(backup.Path, allowNewerTarget: true);

        Assert.True(File.Exists(result.PreservedPreviousDatabase));
        Assert.True(File.Exists(result.AuditPath));

        var repo = new SqliteCalendarRepository(fx.Factory);
        Assert.Single((await repo.GetEventAsync(kept.Id)).Items);
        Assert.Empty((await repo.GetEventAsync(later.Id)).Items);

        // The discarded row still exists in the preserved copy, which is what makes the override recoverable.
        await using var preserved = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={result.PreservedPreviousDatabase};Mode=ReadOnly");
        await preserved.OpenAsync();
        await using var cmd = preserved.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM events";
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.Equal(2L, (long)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Restore_RefusesACorruptedBackup_AndLeavesTheLiveDatabaseAlone()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        var ev = await AddEventAsync(fx, "Still here");

        var backup = await BackupsIn(fx).CreateAsync(fx.Factory.DatabasePath, "0002", "pre-restore");
        Assert.NotNull(backup);
        await using (var fs = new FileStream(backup!.Path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(64);
        }

        var recovery = new DatabaseRecovery(fx.Factory.DatabasePath, BackupsIn(fx));
        var ex = await Assert.ThrowsAsync<RecoveryException>(() => recovery.RestoreAsync(backup.Path, allowNewerTarget: true));

        Assert.Equal(RecoveryRefusal.BackupCorrupt, ex.Refusal);
        var repo = new SqliteCalendarRepository(fx.Factory);
        Assert.Single((await repo.GetEventAsync(ev.Id)).Items);
    }

    [Fact]
    public async Task Restore_RefusesAMissingBackup()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        var recovery = new DatabaseRecovery(fx.Factory.DatabasePath, BackupsIn(fx));

        var ex = await Assert.ThrowsAsync<RecoveryException>(
            () => recovery.RestoreAsync(Path.Combine(fx.Factory.DatabasePath, "..", "nope.db")));
        Assert.Equal(RecoveryRefusal.BackupMissing, ex.Refusal);
    }

    [Fact]
    public async Task Restore_RefusesWhenTheLiveDatabaseHasNewerMigrations()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        var backup = await BackupsIn(fx).CreateAsync(fx.Factory.DatabasePath, "0001", "pre-restore");

        // Pretend the live database moved ahead of the backup.
        await RawRowWriter.ExecuteAsync(fx.Factory,
            "INSERT INTO schema_migrations(version, applied_utc, checksum) VALUES ('0003_imaginary', '2030-01-01T00:00:00Z', 'x')");

        var recovery = new DatabaseRecovery(fx.Factory.DatabasePath, BackupsIn(fx));
        var ex = await Assert.ThrowsAsync<RecoveryException>(() => recovery.RestoreAsync(backup!.Path));

        Assert.Equal(RecoveryRefusal.WouldDiscardNewerData, ex.Refusal);
        Assert.Contains("allowNewerTarget", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_WritesAnAuditLine()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        await AddEventAsync(fx, "Audited");
        var backup = await BackupsIn(fx).CreateAsync(fx.Factory.DatabasePath, "0002", "pre-restore");

        var recovery = new DatabaseRecovery(fx.Factory.DatabasePath, BackupsIn(fx));
        var result = await recovery.RestoreAsync(backup!.Path);

        var lines = await File.ReadAllLinesAsync(result.AuditPath);
        var entry = Assert.Single(lines);
        Assert.Contains("\"Action\":\"restore\"", entry, StringComparison.Ordinal);
        Assert.Contains("pre-restore", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_RemovesWalSidecarsSoTheOldFileCannotLeakBack()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        var ev = await AddEventAsync(fx, "Kept");
        var backup = await BackupsIn(fx).CreateAsync(fx.Factory.DatabasePath, "0002", "pre-restore");

        var wal = fx.Factory.DatabasePath + "-wal";
        Assert.True(File.Exists(wal));

        var recovery = new DatabaseRecovery(fx.Factory.DatabasePath, BackupsIn(fx));
        await recovery.RestoreAsync(backup!.Path);

        // Reading the restored database must not resurrect frames from the replaced file.
        var repo = new SqliteCalendarRepository(fx.Factory);
        var loaded = await repo.GetEventAsync(ev.Id);
        Assert.Empty(loaded.Rejected);
        Assert.Single(loaded.Items);
    }
}
