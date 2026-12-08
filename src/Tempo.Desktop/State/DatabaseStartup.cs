using Tempo.Application;
using Tempo.Persistence.Sqlite;

namespace Tempo.Desktop.State;

/// <summary>
/// The outcome of opening the database at startup. It is a value, not a side effect, so the caller can log it,
/// show it, or decide to run without it — and so the behaviour can be tested without an Avalonia application.
/// </summary>
/// <param name="Succeeded">False when the database could not be opened or migrated.</param>
/// <param name="MigrationsApplied">Migrations applied by this run; empty when the schema was already current.</param>
/// <param name="Scan">The diagnostic scan, or null when the database never opened.</param>
/// <param name="FailureMessage">Why the database is unusable, or null on success.</param>
public sealed record DatabaseStartupResult(
    bool Succeeded,
    IReadOnlyList<string> MigrationsApplied,
    DatabaseScanReport? Scan,
    string? FailureMessage)
{
    /// <summary>True only when the database opened and every stored record was readable.</summary>
    public bool IsComplete => Succeeded && Scan is { IsComplete: true };

    public static DatabaseStartupResult Failed(string message) => new(false, [], null, message);
}

/// <summary>
/// Opens the database and reports what it found, without deciding what the UI should do about it.
/// <para>
/// Startup is deliberately split into "open and migrate" and "scan": the scan is the only thing that can see
/// rows no range query would return (unparseable dates, unusable timing kinds), and it is read-only. A rejected
/// row is reported, never repaired, rewritten or deleted — the user's data is not ours to tidy.
/// </para>
/// </summary>
public static class DatabaseStartup
{
    /// <summary>The database lives beside the user's local application data, not in the install directory.</summary>
    public static string DefaultDatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo", "tempo.db");

    public static async Task<DatabaseStartupResult> InitialiseAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var factory = new SqliteConnectionFactory(databasePath);
            var applied = await new MigrationRunner(factory).MigrateAsync(cancellationToken).ConfigureAwait(false);
            var scan = await new SqliteCalendarRepository(factory).ScanEventsAsync(cancellationToken).ConfigureAwait(false);
            return new DatabaseStartupResult(true, applied, scan, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The message is carried, not swallowed: the caller logs it and the UI can say the app is running
            // without persistence rather than presenting an empty calendar as if it were the whole truth.
            return DatabaseStartupResult.Failed($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>One actionable line per rejected record: which table, which row, why, and the offending value.</summary>
    public static IEnumerable<string> DescribeRejections(DatabaseStartupResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Scan is null)
        {
            yield break;
        }

        foreach (var rejection in result.Scan.Rejected)
        {
            yield return $"Rejected {rejection.Table} row '{rejection.RecordId}' ({rejection.Reason}): {rejection.Detail}";
        }
    }
}
