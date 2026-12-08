namespace Tempo.Persistence.Sqlite;

/// <summary>Why migration history could not be trusted. Each maps to a different thing a user must do.</summary>
public enum MigrationFailure
{
    /// <summary>A migration that was applied no longer matches the script shipped in this build.</summary>
    ChecksumMismatch,

    /// <summary>The database records a migration this build does not contain.</summary>
    UnknownMigration,

    /// <summary>A migration is missing from the middle of the applied history.</summary>
    HistoryGap,

    /// <summary>The ledger exists but its contents cannot be read.</summary>
    UnreadableHistory
}

/// <summary>
/// Migration history does not match the migrations in this build. The database is left exactly as it was:
/// this is thrown before any script runs and before any backup is superseded.
/// </summary>
public sealed class MigrationIntegrityException : Exception
{
    public MigrationIntegrityException(MigrationFailure failure, string version, string message)
        : base(message)
    {
        Failure = failure;
        Version = version;
    }

    public MigrationFailure Failure { get; }

    /// <summary>The migration version involved, or <c>(history)</c> when the problem is the ledger itself.</summary>
    public string Version { get; }

    /// <summary>A one-line explanation a user can act on, without a stack trace.</summary>
    public string Remedy => Failure switch
    {
        MigrationFailure.ChecksumMismatch =>
            "The database was created by a different version of a migration. Restore the pre-migration backup " +
            "that matches this database, or install the build that applied it. Do not edit the checksum.",
        MigrationFailure.UnknownMigration =>
            "This database has been used by a newer TEMPO. Install that version, or restore a backup taken " +
            "before it was upgraded.",
        MigrationFailure.HistoryGap =>
            "A migration is missing from the database history, which means a migration file was removed or " +
            "renumbered after release. Restore a backup and reinstall the released build.",
        _ => "The migration ledger could not be read. Copy the database file somewhere safe before attempting repair."
    };
}
