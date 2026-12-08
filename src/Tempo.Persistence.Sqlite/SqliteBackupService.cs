using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Tempo.Persistence.Sqlite;

/// <summary>A backup file plus the metadata that makes it traceable to a source and a target schema.</summary>
/// <param name="Path">Absolute path of the database copy.</param>
/// <param name="SourceVersion">Schema version of the database that was copied (the last applied migration).</param>
/// <param name="TargetVersion">Migration that was about to be applied when the copy was taken.</param>
/// <param name="CreatedUtc">When the copy was taken.</param>
/// <param name="Sha256">Hash of the copy, so later tampering or truncation is detectable.</param>
/// <param name="Bytes">Size of the copy in bytes.</param>
public sealed record BackupRecord(
    string Path,
    string SourceVersion,
    string TargetVersion,
    DateTimeOffset CreatedUtc,
    string Sha256,
    long Bytes)
{
    public string MetadataPath => Path + ".json";
}

/// <summary>
/// Creates and enumerates pre-migration backups.
/// <para>
/// Backups use SQLite's online backup API rather than copying the file: in WAL mode a plain file copy can
/// miss committed pages that still live in the -wal file, which is exactly the moment a safety copy must not
/// be wrong. Every copy is verified with <c>PRAGMA integrity_check</c> and hashed before it counts as a backup.
/// </para>
/// </summary>
public sealed class SqliteBackupService
{
    /// <summary>How many backups are kept. The newest is never pruned, and pruning only ever removes old copies.</summary>
    public const int RetentionCount = 10;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _directory;

    public SqliteBackupService(string backupDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupDirectory);
        _directory = Path.GetFullPath(backupDirectory);
    }

    public string Directory => _directory;

    /// <summary>
    /// Copies <paramref name="databasePath"/> and verifies the copy. Returns null when there is nothing to
    /// protect (no database file yet, or an empty one), which is the first-run case.
    /// </summary>
    /// <exception cref="InvalidOperationException">The copy could not be created or did not pass integrity checking.</exception>
    public async Task<BackupRecord?> CreateAsync(string databasePath, string sourceVersion, string targetVersion, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(sourceVersion);
        ArgumentNullException.ThrowIfNull(targetVersion);

        if (!File.Exists(databasePath) || new FileInfo(databasePath).Length == 0)
        {
            return null;
        }

        System.IO.Directory.CreateDirectory(_directory);

        var created = DateTimeOffset.UtcNow;
        var name = $"tempo-{created.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture)}" +
                   $"-from-{Safe(sourceVersion)}-to-{Safe(targetVersion)}.db";
        var finalPath = System.IO.Path.Combine(_directory, name);
        var tempPath = finalPath + ".tmp";

        try
        {
            await CopyAsync(databasePath, tempPath, ct).ConfigureAwait(false);
            var integrity = await IntegrityAsync(tempPath, ct).ConfigureAwait(false);
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Backup integrity check failed: {integrity}.");

            var hash = await HashAsync(tempPath, ct).ConfigureAwait(false);
            var bytes = new FileInfo(tempPath).Length;
            File.Move(tempPath, finalPath, overwrite: false);

            var record = new BackupRecord(finalPath, sourceVersion, targetVersion, created, hash, bytes);
            await File.WriteAllTextAsync(record.MetadataPath,
                JsonSerializer.Serialize(new BackupMetadata(record, databasePath), JsonOptions), ct).ConfigureAwait(false);

            PruneKeepingNewest();
            return record;
        }
        catch
        {
            // A half-written copy must never be mistaken for a usable backup.
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>Every backup that has both a file and readable metadata, newest first.</summary>
    public IReadOnlyList<BackupRecord> List()
    {
        if (!System.IO.Directory.Exists(_directory)) return [];

        var records = new List<BackupRecord>();
        foreach (var metadata in System.IO.Directory.EnumerateFiles(_directory, "*.db.json"))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<BackupMetadata>(File.ReadAllText(metadata));
                if (parsed is null || !File.Exists(parsed.Backup.Path)) continue;
                records.Add(parsed.Backup with
                {
                    Bytes = new FileInfo(parsed.Backup.Path).Length
                });
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                // Unreadable metadata means the backup cannot be trusted; it is skipped, not deleted.
            }
        }

        return records.OrderByDescending(r => r.CreatedUtc).ToList();
    }

    /// <summary>Confirms a backup still matches its recorded hash and passes integrity checking.</summary>
    public static async Task<bool> VerifyAsync(string backupPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        if (!File.Exists(backupPath)) return false;

        try
        {
            var integrity = await IntegrityAsync(backupPath, ct).ConfigureAwait(false);
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase)) return false;
            var metadataPath = backupPath + ".json";
            if (!File.Exists(metadataPath)) return false;
            var parsed = JsonSerializer.Deserialize<BackupMetadata>(await File.ReadAllTextAsync(metadataPath, ct).ConfigureAwait(false));
            if (parsed is null) return false;
            var hash = await HashAsync(backupPath, ct).ConfigureAwait(false);
            return string.Equals(hash, parsed.Backup.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or JsonException or SqliteException)
        {
            return false;
        }
    }

    /// <summary>Copies through the same online-backup mechanism used for creation, so recovery keeps WAL consistency.</summary>
    internal static async Task CopyAsync(string sourcePath, string destinationPath, CancellationToken ct)
    {
        await using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await source.OpenAsync(ct).ConfigureAwait(false);

        await using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        await destination.OpenAsync(ct).ConfigureAwait(false);

        source.BackupDatabase(destination);
    }

    /// <summary>Runs SQLite's own integrity check against a file and returns its verdict.</summary>
    private static async Task<string> IntegrityAsync(string path, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        return (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) as string ?? "(no result)";
    }

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private void PruneKeepingNewest()
    {
        var all = List();
        // List() is newest-first and never includes the copy just written if its metadata was unreadable,
        // so pruning cannot delete the backup this call created.
        foreach (var old in all.Skip(RetentionCount))
        {
            TryDelete(old.Path);
            TryDelete(old.MetadataPath);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* a backup that cannot be pruned is harmless; deleting is best effort */ }
        catch (UnauthorizedAccessException) { /* same */ }
    }

    private static string Safe(string version)
    {
        var cleaned = new string(version.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        return cleaned.Length == 0 ? "unknown" : cleaned;
    }

    /// <summary>The sidecar file that makes a backup self-describing after the fact.</summary>
    /// <summary>Identifies the sidecar format so a future change can be detected rather than misread.</summary>
    public const string MetadataFormat = "tempo-backup/1";

    private sealed record BackupMetadata(BackupRecord Backup, string SourceDatabase)
    {
        public string Format { get; init; } = MetadataFormat;
    }
}
