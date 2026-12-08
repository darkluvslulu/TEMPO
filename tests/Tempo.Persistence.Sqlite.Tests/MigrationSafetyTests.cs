using Microsoft.Data.Sqlite;
using Tempo.Persistence.Sqlite;

namespace Tempo.Persistence.Sqlite.Tests;

/// <summary>
/// Migration integrity and the backup that must exist before a schema change. Every test asserts something
/// about what did <em>not</em> happen as well: no script ran, no row was touched, no checksum was rewritten.
/// </summary>
public class MigrationIntegrityTests
{
    private static string ScriptSql(string version)
    {
        var assembly = typeof(MigrationRunner).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith($"{version}.sql", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Builds the state a Phase 9 install left behind: schema at 0001, ledger without checksums.</summary>
    private static async Task CreatePhase9DatabaseAsync(SqliteFixture fx)
    {
        await RawRowWriter.ExecuteAsync(fx.Factory, ScriptSql("0001_initial"));
        await RawRowWriter.ExecuteAsync(fx.Factory, """
            CREATE TABLE schema_migrations (version TEXT PRIMARY KEY NOT NULL, applied_utc TEXT NOT NULL) STRICT;
            INSERT INTO schema_migrations(version, applied_utc) VALUES ('0001_initial', '2026-01-01T00:00:00.0000000Z');
            """);
    }

    [Fact]
    public void Checksum_IsStableAcrossLineEndingsAndBom()
    {
        var lf = MigrationScript.ComputeChecksum("CREATE TABLE a (b TEXT);\n-- note\n");
        var crlf = MigrationScript.ComputeChecksum("CREATE TABLE a (b TEXT);\r\n-- note\r\n");
        var bom = MigrationScript.ComputeChecksum("\uFEFFCREATE TABLE a (b TEXT);\n-- note\n");

        Assert.Equal(lf, crlf);
        Assert.Equal(lf, bom);
        // A real edit is still detected: normalisation is about line endings, not about content.
        Assert.NotEqual(lf, MigrationScript.ComputeChecksum("CREATE TABLE a (b TEXT);\n-- notes\n"));
    }

    [Fact]
    public async Task FreshDatabase_AppliesEverything_AndHasNothingToBackUp()
    {
        using var fx = new SqliteFixture();
        var result = await new MigrationRunner(fx.Factory).MigrateWithReportAsync();

        Assert.Equal(["0001_initial", "0002_event_detail_and_soft_delete"], result.Applied);
        Assert.Null(result.BackupPath); // nothing existed to protect
        Assert.Equal("0002_event_detail_and_soft_delete", result.SchemaVersion);
    }

    [Fact]
    public async Task Phase9History_AdoptsChecksumsOnce_AndSaysSo()
    {
        using var fx = new SqliteFixture();
        await CreatePhase9DatabaseAsync(fx);

        var first = await new MigrationRunner(fx.Factory).MigrateWithReportAsync();
        Assert.Equal(["0001_initial"], first.AdoptedChecksums);
        Assert.Equal(["0002_event_detail_and_soft_delete"], first.Applied);

        var second = await new MigrationRunner(fx.Factory).MigrateWithReportAsync();
        Assert.Empty(second.AdoptedChecksums); // the baseline is recorded, not re-recorded
        Assert.Empty(second.Applied);

        Assert.Equal(1L, await RawRowWriter.ScalarAsync(fx.Factory, "SELECT COUNT(*) FROM migration_notes"));
    }

    [Fact]
    public async Task EmptyChecksums_AreBaselinedWithoutChangingAnyMigration()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        await RawRowWriter.ExecuteAsync(fx.Factory, "UPDATE schema_migrations SET checksum = NULL");

        var result = await new MigrationRunner(fx.Factory).MigrateWithReportAsync();

        Assert.Equal(2, result.AdoptedChecksums.Count);
        Assert.Empty(result.Applied);
        // Adoption records a baseline; afterwards no ledger row is left without one.
        Assert.Equal(0L, await RawRowWriter.ScalarAsync(fx.Factory, "SELECT COUNT(*) FROM schema_migrations WHERE checksum IS NULL"));
    }

    [Fact]
    public async Task ModifiedHistoricalMigration_StopsTheRunBeforeAnythingIsApplied()
    {
        using var fx = new SqliteFixture();
        await CreatePhase9DatabaseAsync(fx);
        // Pretend 0001 was applied from a script that has since been edited.
        await RawRowWriter.ExecuteAsync(fx.Factory, "ALTER TABLE schema_migrations ADD COLUMN checksum TEXT NULL");
        await RawRowWriter.ExecuteAsync(fx.Factory,
            "UPDATE schema_migrations SET checksum = 'not-the-real-checksum' WHERE version = '0001_initial'");

        var ex = await Assert.ThrowsAsync<MigrationIntegrityException>(
            () => new MigrationRunner(fx.Factory).MigrateWithReportAsync());

        Assert.Equal(MigrationFailure.ChecksumMismatch, ex.Failure);
        Assert.Equal("0001_initial", ex.Version);
        Assert.Contains("never be edited", ex.Message, StringComparison.Ordinal);
        // 0002 must not have run, and the checksum must not have been "fixed".
        Assert.Equal(0L, await RawRowWriter.ScalarAsync(fx.Factory,
            "SELECT COUNT(*) FROM pragma_table_info('events') WHERE name = 'color_hex'"));
        Assert.Equal("not-the-real-checksum", await StringScalarAsync(fx,
            "SELECT checksum FROM schema_migrations WHERE version = '0001_initial'"));
    }

    [Fact]
    public async Task UnknownMigration_IsRejected()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        await RawRowWriter.ExecuteAsync(fx.Factory,
            "INSERT INTO schema_migrations(version, applied_utc, checksum) VALUES ('0009_from_the_future', '2030-01-01T00:00:00Z', 'x')");

        var ex = await Assert.ThrowsAsync<MigrationIntegrityException>(
            () => new MigrationRunner(fx.Factory).MigrateWithReportAsync());

        Assert.Equal(MigrationFailure.UnknownMigration, ex.Failure);
        Assert.Equal("0009_from_the_future", ex.Version);
        Assert.Contains("newer TEMPO", ex.Remedy, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingHistoryRow_IsRejectedAsAGap()
    {
        using var fx = new SqliteFixture();
        await new MigrationRunner(fx.Factory).MigrateAsync();
        // The 0001 ledger row disappears while 0002 is still recorded: history was edited, not extended.
        await RawRowWriter.ExecuteAsync(fx.Factory, "DELETE FROM schema_migrations WHERE version = '0001_initial'");

        var ex = await Assert.ThrowsAsync<MigrationIntegrityException>(
            () => new MigrationRunner(fx.Factory).MigrateWithReportAsync());

        Assert.Equal(MigrationFailure.HistoryGap, ex.Failure);
        Assert.Equal("0001_initial", ex.Version);
    }

    [Fact]
    public async Task Upgrade_TakesAVerifiedBackupBeforeTouchingExistingData()
    {
        using var fx = new SqliteFixture();
        await CreatePhase9DatabaseAsync(fx);
        var calendarId = Guid.NewGuid();
        await RawRowWriter.ExecuteAsync(fx.Factory,
            $"INSERT INTO calendars(id, name, color_hex, time_zone_id) VALUES ('{calendarId}', 'Work', '#A58BD6', 'UTC')");
        var eventId = await RawRowWriter.InsertEventAsync(fx.Factory, calendarId, timingKind: 1,
            timeZoneId: null, startDate: "2026-06-10", endDate: "2026-06-10");

        var result = await new MigrationRunner(fx.Factory).MigrateWithReportAsync();

        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath));
        Assert.True(await SqliteBackupService.VerifyAsync(result.BackupPath!));

        var metadata = await File.ReadAllTextAsync(result.BackupPath + ".json");
        Assert.Contains("0001_initial", metadata, StringComparison.Ordinal);
        Assert.Contains("0002_event_detail_and_soft_delete", metadata, StringComparison.Ordinal);

        // The user's row is still there, now readable through the mapper with the new nullable columns.
        var repo = new SqliteCalendarRepository(fx.Factory);
        Assert.Single((await repo.GetEventAsync(new Domain.EventId(Guid.Parse(eventId)))).Items);
    }

    [Fact]
    public async Task FailedBackup_StopsTheMigration()
    {
        using var fx = new SqliteFixture();
        await CreatePhase9DatabaseAsync(fx);

        // A file where the backup directory should be: the copy cannot be written, so nothing may be applied.
        var blocked = Path.Combine(Path.GetDirectoryName(fx.Factory.DatabasePath)!, "backups");
        await File.WriteAllTextAsync(blocked, "not a directory");

        await Assert.ThrowsAnyAsync<IOException>(() => new MigrationRunner(fx.Factory).MigrateWithReportAsync());

        Assert.Equal(0L, await RawRowWriter.ScalarAsync(fx.Factory,
            "SELECT COUNT(*) FROM pragma_table_info('events') WHERE name = 'color_hex'"));
        Assert.Equal(1L, await RawRowWriter.ScalarAsync(fx.Factory, "SELECT COUNT(*) FROM schema_migrations"));
    }

    private static async Task<string?> StringScalarAsync(SqliteFixture fx, string sql)
    {
        await using var conn = await fx.Factory.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync() as string;
    }
}

/// <summary>Backup mechanics: consistency, integrity verification and retention.</summary>
public class BackupTests
{
    [Fact]
    public async Task Backup_CopiesCommittedWalData()
    {
        using var fx = new SqliteFixture();
        var repo = await fx.CreateMigratedRepositoryAsync();
        var cal = Domain.TempoCalendar.Create("Work");
        await repo.AddCalendarAsync(cal);
        await RawRowWriter.ExecuteAsync(fx.Factory, "PRAGMA wal_checkpoint(TRUNCATE)");

        var backup = await new SqliteBackupService(Path.Combine(Path.GetTempPath(), "tempo-bak-" + Guid.NewGuid().ToString("N")))
            .CreateAsync(fx.Factory.DatabasePath, "0002", "0003");

        Assert.NotNull(backup);
        Assert.True(await SqliteBackupService.VerifyAsync(backup!.Path));

        // Scoped and unpooled: Windows will not delete a directory while a connection to a file inside it is
        // still open, and a pooled connection keeps holding the file after it is disposed.
        long rows;
        await using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = backup.Path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString()))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM calendars";
            rows = (long)(await cmd.ExecuteScalarAsync())!;
        }

        Assert.Equal(1L, rows);
        Directory.Delete(Path.GetDirectoryName(backup.Path)!, recursive: true);
    }

    [Fact]
    public async Task CorruptedBackup_IsNotVerified()
    {
        using var fx = new SqliteFixture();
        await fx.CreateMigratedRepositoryAsync();
        var dir = Path.Combine(Path.GetTempPath(), "tempo-bak-" + Guid.NewGuid().ToString("N"));
        var service = new SqliteBackupService(dir);
        var backup = await service.CreateAsync(fx.Factory.DatabasePath, "0002", "0003");
        Assert.NotNull(backup);

        // Truncation is the realistic corruption: a copy interrupted by a power loss or a full disk.
        await using (var fs = new FileStream(backup!.Path, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(Math.Max(1, fs.Length / 3));
        }

        Assert.False(await SqliteBackupService.VerifyAsync(backup.Path));

        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task MissingBackupFile_IsSkippedWhenListing()
    {
        using var fx = new SqliteFixture();
        await fx.CreateMigratedRepositoryAsync();
        var dir = Path.Combine(Path.GetTempPath(), "tempo-bak-" + Guid.NewGuid().ToString("N"));
        var service = new SqliteBackupService(dir);
        var backup = await service.CreateAsync(fx.Factory.DatabasePath, "0002", "0003");

        File.Delete(backup!.Path);

        Assert.Empty(service.List());
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task EmptyDatabase_NeedsNoBackup()
    {
        using var fx = new SqliteFixture();
        var service = new SqliteBackupService(Path.Combine(Path.GetTempPath(), "tempo-bak-" + Guid.NewGuid().ToString("N")));
        Assert.Null(await service.CreateAsync(fx.Factory.DatabasePath, "empty", "0001"));
    }

    [Fact]
    public async Task Metadata_IsSelfDescribing()
    {
        using var fx = new SqliteFixture();
        await fx.CreateMigratedRepositoryAsync();
        var dir = Path.Combine(Path.GetTempPath(), "tempo-bak-" + Guid.NewGuid().ToString("N"));
        var backup = await new SqliteBackupService(dir).CreateAsync(fx.Factory.DatabasePath, "0002_a", "0003_b");

        var json = await File.ReadAllTextAsync(backup!.MetadataPath);
        Assert.Contains("tempo-backup/1", json, StringComparison.Ordinal);
        Assert.Contains(backup.Sha256, json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("0003_b", json, StringComparison.Ordinal);

        Directory.Delete(dir, recursive: true);
    }
}
