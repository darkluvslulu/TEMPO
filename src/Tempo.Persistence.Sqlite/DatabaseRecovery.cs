using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Tempo.Persistence.Sqlite;

/// <summary>Why a restore was refused. Each reason means the live database was left untouched.</summary>
public enum RecoveryRefusal
{
    /// <summary>The backup file or its metadata is missing.</summary>
    BackupMissing,

    /// <summary>The backup failed its integrity check or no longer matches its recorded hash.</summary>
    BackupCorrupt,

    /// <summary>The backup predates the live database, so restoring it would discard newer data.</summary>
    WouldDiscardNewerData
}

/// <summary>A recovery was refused before anything was written.</summary>
public sealed class RecoveryException(RecoveryRefusal refusal, string message) : Exception(message)
{
    public RecoveryRefusal Refusal { get; } = refusal;
}

/// <summary>What a successful restore did, including where the previous database was kept.</summary>
public sealed record RecoveryResult(
    string RestoredFrom,
    string PreservedPreviousDatabase,
    string AuditPath,
    string SchemaVersion);

/// <summary>
/// Restores a database from a pre-migration backup.
/// <para>
/// This is not a migration rollback, and the code never describes it as one: a rollback would run schema
/// changes in reverse, whereas this replaces the whole database with an earlier copy. Everything written
/// after that copy is lost from the live file, so it is preserved beside the backup first, the backup is
/// verified before use, and a restore over newer data is refused unless the caller says so explicitly.
/// </para>
/// <para>
/// A restore requires exclusive access: it replaces the database file and removes its WAL sidecars, so it
/// must not run while the application holds a connection. It is never called automatically.
/// </para>
/// </summary>
public sealed class DatabaseRecovery
{
    private const string AuditFileName = "recovery-audit.jsonl";

    private readonly string _databasePath;
    private readonly SqliteBackupService _backups;

    public DatabaseRecovery(string databasePath, SqliteBackupService backups)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(backups);
        _databasePath = Path.GetFullPath(databasePath);
        _backups = backups;
    }

    /// <summary>Backups this installation knows about, newest first. Corrupted ones are still listed.</summary>
    public IReadOnlyList<BackupRecord> Backups() => _backups.List();

    /// <summary>
    /// Replaces the live database with <paramref name="backupPath"/>.
    /// </summary>
    /// <param name="backupPath">A backup created by <see cref="SqliteBackupService"/>.</param>
    /// <param name="allowNewerTarget">
    /// Required when the live database contains changes the backup does not: newer migrations, or events
    /// written later. Without it the restore is refused.
    /// </param>
    /// <exception cref="RecoveryException">The backup is unusable or would discard newer data.</exception>
    public async Task<RecoveryResult> RestoreAsync(string backupPath, bool allowNewerTarget = false, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        var backupFull = Path.GetFullPath(backupPath);

        if (!File.Exists(backupFull) || !File.Exists(backupFull + ".json"))
        {
            throw new RecoveryException(RecoveryRefusal.BackupMissing,
                $"No backup and metadata found at '{backupFull}'. Nothing was changed.");
        }

        if (!await SqliteBackupService.VerifyAsync(backupFull, ct).ConfigureAwait(false))
        {
            throw new RecoveryException(RecoveryRefusal.BackupCorrupt,
                $"Backup '{Path.GetFileName(backupFull)}' failed its integrity or checksum check. Nothing was changed.");
        }

        var backup = await SummariseAsync(backupFull, ct).ConfigureAwait(false);
        var live = File.Exists(_databasePath) ? await SummariseAsync(_databasePath, ct).ConfigureAwait(false) : null;

        var newerMigrations = live is not null && live.Versions.Except(backup.Versions, StringComparer.Ordinal).Any();
        var newerWrites = live?.NewestWriteMs > backup.NewestWriteMs;

        if ((newerMigrations || newerWrites) && !allowNewerTarget)
        {
            throw new RecoveryException(RecoveryRefusal.WouldDiscardNewerData,
                $"The live database is newer than '{Path.GetFileName(backupFull)}' " +
                $"({(newerMigrations ? "it has migrations the backup lacks" : "it contains later changes")}). " +
                "Restoring would discard that data. Pass allowNewerTarget to confirm, after copying the database elsewhere.");
        }

        // Preserve the live file before replacing it, using the same consistent-copy mechanism as backups.
        var preserved = File.Exists(_databasePath)
            ? await _backups.CreateAsync(_databasePath, live?.SchemaVersion ?? "unknown", "pre-restore", ct).ConfigureAwait(false)
            : null;

        var preservedPath = preserved?.Path ?? "(none: no live database)";

        await ReplaceAsync(backupFull, ct).ConfigureAwait(false);

        var auditPath = Path.Combine(_backups.Directory, AuditFileName);
        await AppendAuditAsync(auditPath, new RecoveryAuditEntry(
            DateTimeOffset.UtcNow,
            "restore",
            backupFull,
            preservedPath,
            backup.SchemaVersion,
            allowNewerTarget,
            newerMigrations,
            newerWrites), ct).ConfigureAwait(false);

        return new RecoveryResult(backupFull, preservedPath, auditPath, backup.SchemaVersion);
    }

    /// <summary>Copies the backup over the live database and clears the WAL sidecars that belong to the old file.</summary>
    private async Task ReplaceAsync(string backupPath, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        // Sidecars of the file being replaced would otherwise be applied to the restored database.
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            var sidecar = _databasePath + suffix;
            if (File.Exists(sidecar)) File.Delete(sidecar);
        }

        await using (var source = File.OpenRead(backupPath))
        await using (var destination = new FileStream(_databasePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await source.CopyToAsync(destination, ct).ConfigureAwait(false);
        }
    }

    private static async Task<DatabaseSummary> SummariseAsync(string path, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);

        var versions = new HashSet<string>(StringComparer.Ordinal);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'schema_migrations'";
            var hasLedger = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
            if (hasLedger)
            {
                cmd.CommandText = "SELECT version FROM schema_migrations";
                await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await r.ReadAsync(ct).ConfigureAwait(false)) versions.Add(r.GetString(0));
            }
        }

        long? newestWrite = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'events'";
            if (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null)
            {
                cmd.CommandText = "SELECT MAX(updated_ms) FROM events";
                newestWrite = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as long?;
            }
        }

        var schemaVersion = versions.Count == 0
            ? "empty"
            : versions.Max(MigrationScript.VersionComparer)!;

        return new DatabaseSummary(versions, newestWrite, schemaVersion);
    }

    private static async Task AppendAuditAsync(string path, RecoveryAuditEntry entry, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var line = JsonSerializer.Serialize(entry) + Environment.NewLine;
        await File.AppendAllTextAsync(path, line, ct).ConfigureAwait(false);
    }

    private sealed record DatabaseSummary(HashSet<string> Versions, long? NewestWriteMs, string SchemaVersion);

    private sealed record RecoveryAuditEntry(
        DateTimeOffset Utc,
        string Action,
        string RestoredFrom,
        string PreservedPrevious,
        string SchemaVersion,
        bool AllowedNewerTarget,
        bool LiveHadNewerMigrations,
        bool LiveHadLaterWrites);
}
