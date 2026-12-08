using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;

namespace Tempo.Persistence.Sqlite;

/// <summary>What a migration run did. Empty <see cref="Applied"/> means the schema was already current.</summary>
/// <param name="Applied">Migrations applied by this run, in order.</param>
/// <param name="AdoptedChecksums">
/// Migrations whose ledger row predates checksums and whose checksum was therefore recorded for the first
/// time. This is bookkeeping about a row that had no checksum, never a replacement of one that mismatched.
/// </param>
/// <param name="BackupPath">The pre-migration backup taken before this run applied anything, or null.</param>
/// <param name="SchemaVersion">The newest applied migration after the run, or <c>empty</c>.</param>
public sealed record MigrationResult(
    IReadOnlyList<string> Applied,
    IReadOnlyList<string> AdoptedChecksums,
    string? BackupPath,
    string SchemaVersion)
{
    public static MigrationResult None(string schemaVersion) => new([], [], null, schemaVersion);

    /// <summary>True when nothing was applied and no checksum baseline had to be recorded.</summary>
    public bool IsNoOp => Applied.Count == 0 && AdoptedChecksums.Count == 0;
}

/// <summary>
/// Applies embedded, ordered *.sql migrations exactly once each, each in its own transaction, after proving
/// the recorded history still matches the scripts in this build.
/// <para>
/// Order of operations is deliberate: verify history, then back up, then write. A mismatch stops the run
/// before anything is touched, and a failed backup stops it before any schema change.
/// </para>
/// </summary>
public sealed class MigrationRunner
{
    private const string Marker = ".Migrations.";

    private readonly SqliteConnectionFactory _factory;
    private readonly SqliteBackupService _backups;

    /// <param name="factory">Connection factory for the database being migrated.</param>
    /// <param name="backups">
    /// Where pre-migration copies go. Defaults to a <c>backups</c> directory beside the database, so a run
    /// cannot be unprotected by omission.
    /// </param>
    public MigrationRunner(SqliteConnectionFactory factory, SqliteBackupService? backups = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
        _backups = backups ?? new SqliteBackupService(
            Path.Combine(Path.GetDirectoryName(factory.DatabasePath) ?? ".", "backups"));
    }

    /// <summary>Applies pending migrations and returns their versions. Throws on integrity or backup failure.</summary>
    public async Task<IReadOnlyList<string>> MigrateAsync(CancellationToken ct = default) =>
        (await MigrateWithReportAsync(ct).ConfigureAwait(false)).Applied;

    /// <summary>Applies pending migrations and reports what happened, including any backup taken.</summary>
    /// <exception cref="MigrationIntegrityException">Recorded history does not match this build's scripts.</exception>
    /// <exception cref="InvalidOperationException">A required pre-migration backup could not be created or verified.</exception>
    public async Task<MigrationResult> MigrateWithReportAsync(CancellationToken ct = default)
    {
        await using var conn = await _factory.OpenAsync(ct).ConfigureAwait(false);
        await EnsureLedgerAsync(conn, ct).ConfigureAwait(false);

        var history = await ReadHistoryAsync(conn, ct).ConfigureAwait(false);
        var scripts = LoadScripts();

        var adopted = await VerifyHistoryAsync(conn, history, scripts, ct).ConfigureAwait(false);

        var appliedVersions = history.Keys.ToHashSet(StringComparer.Ordinal);
        var pending = scripts.Where(s => !appliedVersions.Contains(s.Version)).ToList();

        var schemaVersion = history.Count == 0 ? "empty" : history.Keys.Max(MigrationScript.VersionComparer)!;

        if (pending.Count == 0)
        {
            // Adoption still matters here: a pre-checksum database that is already current must still get
            // its baseline recorded, otherwise it would stay unverifiable forever.
            return new MigrationResult([], adopted, null, schemaVersion);
        }

        // The copy is taken before the first schema change and its failure aborts the run: migrating without
        // a verified copy is the one thing this class must never do. A database with no applied migrations
        // holds no user data yet, so there is nothing to protect and no copy is forced.
        var backup = history.Count == 0
            ? null
            : await _backups.CreateAsync(_factory.DatabasePath, schemaVersion, pending[^1].Version, ct).ConfigureAwait(false);

        var applied = new List<string>(pending.Count);
        foreach (var script in pending)
        {
            await ApplyAsync(conn, script, ct).ConfigureAwait(false);
            applied.Add(script.Version);
        }

        return new MigrationResult(applied, adopted, backup?.Path, applied[^1]);
    }

    /// <summary>Reads the ledger, creating it if absent and adding the checksum column to a pre-Phase-10 ledger.</summary>
    private static async Task EnsureLedgerAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using (var create = conn.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version     TEXT PRIMARY KEY NOT NULL,
                    applied_utc TEXT NOT NULL
                ) STRICT;
                CREATE TABLE IF NOT EXISTS migration_notes (
                    version      TEXT PRIMARY KEY NOT NULL,
                    note         TEXT NOT NULL,
                    recorded_utc TEXT NOT NULL
                ) STRICT;
                """;
            await create.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (await HasColumnAsync(conn, "schema_migrations", "checksum", ct).ConfigureAwait(false))
        {
            return;
        }

        await using var alter = conn.CreateCommand();
        alter.CommandText = "ALTER TABLE schema_migrations ADD COLUMN checksum TEXT NULL;";
        await alter.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<bool> HasColumnAsync(SqliteConnection conn, string table, string column, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private static async Task<Dictionary<string, AppliedMigration>> ReadHistoryAsync(SqliteConnection conn, CancellationToken ct)
    {
        var history = new Dictionary<string, AppliedMigration>(StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT version, applied_utc, checksum FROM schema_migrations";
        try
        {
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var version = r.GetString(0);
                history[version] = new AppliedMigration(version, r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2));
            }
        }
        catch (SqliteException ex)
        {
            throw new MigrationIntegrityException(MigrationFailure.UnreadableHistory, "(history)",
                $"The migration ledger could not be read: {ex.Message}");
        }

        return history;
    }

    /// <summary>
    /// Compares recorded history with the scripts embedded in this build. Returns the versions whose checksum
    /// was recorded for the first time; throws for anything a user must resolve by hand.
    /// </summary>
    private static async Task<IReadOnlyList<string>> VerifyHistoryAsync(
        SqliteConnection conn,
        IReadOnlyDictionary<string, AppliedMigration> history,
        IReadOnlyList<MigrationScript> scripts,
        CancellationToken ct)
    {
        var byVersion = scripts.ToDictionary(s => s.Version, StringComparer.Ordinal);

        foreach (var version in history.Keys.Order(MigrationScript.VersionComparer))
        {
            if (!byVersion.ContainsKey(version))
            {
                throw new MigrationIntegrityException(MigrationFailure.UnknownMigration, version,
                    $"The database records migration '{version}', which this build does not contain. " +
                    "This database has been upgraded by a newer version of TEMPO.");
            }
        }

        // A migration that sorts before an already-applied one but is not applied means history was edited
        // (a file removed or renumbered) rather than extended. Applying it now would run it out of order.
        var applied = history.Keys.ToHashSet(StringComparer.Ordinal);
        var newestApplied = applied.Count == 0 ? null : applied.Max(MigrationScript.VersionComparer);
        if (newestApplied is not null)
        {
            var misplaced = scripts.FirstOrDefault(s =>
                !applied.Contains(s.Version) && MigrationScript.CompareVersions(s.Version, newestApplied) < 0);
            if (misplaced is not null)
            {
                throw new MigrationIntegrityException(MigrationFailure.HistoryGap, misplaced.Version,
                    $"Migration '{misplaced.Version}' is not applied but sorts before '{newestApplied}', which is. " +
                    "Migrations may only be appended, never inserted or renumbered.");
            }
        }

        var adopted = new List<string>();
        foreach (var record in history.Values.OrderBy(r => r.Version, MigrationScript.VersionComparer))
        {
            var script = byVersion[record.Version];
            if (record.Checksum is null)
            {
                // Written by a build that predates checksums. Recording its checksum now establishes the
                // baseline; it is not a rewrite of a mismatched value, and the adoption is recorded.
                await AdoptAsync(conn, record, script, ct).ConfigureAwait(false);
                adopted.Add(record.Version);
                continue;
            }

            if (!string.Equals(record.Checksum, script.Checksum, StringComparison.OrdinalIgnoreCase))
            {
                throw new MigrationIntegrityException(MigrationFailure.ChecksumMismatch, record.Version,
                    $"Migration '{record.Version}' was applied with checksum {record.Checksum}, but the script in " +
                    $"this build has {script.Checksum}. A migration that has already run must never be edited.");
            }
        }

        return adopted;
    }

    private static async Task AdoptAsync(SqliteConnection conn, AppliedMigration record, MigrationScript script, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var update = conn.CreateCommand())
        {
            update.Transaction = tx;
            update.CommandText = "UPDATE schema_migrations SET checksum = $c WHERE version = $v AND checksum IS NULL";
            update.Parameters.AddWithValue("$c", script.Checksum);
            update.Parameters.AddWithValue("$v", record.Version);
            await update.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var note = conn.CreateCommand())
        {
            note.Transaction = tx;
            note.CommandText = """
                INSERT INTO migration_notes(version, note, recorded_utc) VALUES ($v, $n, $t)
                ON CONFLICT(version) DO UPDATE SET note = excluded.note, recorded_utc = excluded.recorded_utc
                """;
            note.Parameters.AddWithValue("$v", record.Version);
            note.Parameters.AddWithValue("$n",
                $"Checksum baseline recorded for a migration applied on {record.AppliedUtc} by a build without checksums.");
            note.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            await note.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static async Task ApplyAsync(SqliteConnection conn, MigrationScript script, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = script.Sql;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var rec = conn.CreateCommand())
        {
            rec.Transaction = tx;
            rec.CommandText = "INSERT INTO schema_migrations(version, applied_utc, checksum) VALUES ($v, $t, $c)";
            rec.Parameters.AddWithValue("$v", script.Version);
            rec.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            rec.Parameters.AddWithValue("$c", script.Checksum);
            await rec.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static List<MigrationScript> LoadScripts()
    {
        var assembly = typeof(MigrationRunner).Assembly;
        var scripts = new List<MigrationScript>();
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.Contains(Marker, StringComparison.Ordinal) || !name.EndsWith(".sql", StringComparison.Ordinal))
            {
                continue;
            }

            var version = name[(name.IndexOf(Marker, StringComparison.Ordinal) + Marker.Length)..^4];
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd();
            scripts.Add(new MigrationScript(version, sql, MigrationScript.ComputeChecksum(sql)));
        }

        scripts.Sort((a, b) => MigrationScript.CompareVersions(a.Version, b.Version));
        return scripts;
    }

    private sealed record AppliedMigration(string Version, string AppliedUtc, string? Checksum);
}
