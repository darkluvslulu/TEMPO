using Tempo.Application;
using Tempo.Desktop.State;

namespace Tempo.Desktop.Tests;

/// <summary>
/// P0 data integrity: opening the database at startup must report what it found and must never let a failure
/// look like an empty calendar. These tests use real SQLite files, because the failure being guarded against is
/// the one where a real file is unreadable.
/// </summary>
public sealed class DatabaseStartupTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "tempo-startup-" + Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "tempo.db");

    public DatabaseStartupTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leaked handle on a temp directory must not fail the test run.
        }
    }

    [Fact]
    public async Task EmptyDatabase_MigratesAndReportsComplete()
    {
        var result = await DatabaseStartup.InitialiseAsync(DatabasePath);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Empty(result.FailureMessage ?? "");
        Assert.NotEmpty(result.MigrationsApplied);
        Assert.NotNull(result.Scan);
        Assert.Equal(0, result.Scan!.TotalRows);
        Assert.True(result.IsComplete);
        Assert.Empty(DatabaseStartup.DescribeRejections(result));
    }

    [Fact]
    public async Task SecondStartup_AppliesNoFurtherMigrations()
    {
        await DatabaseStartup.InitialiseAsync(DatabasePath);

        var second = await DatabaseStartup.InitialiseAsync(DatabasePath);

        Assert.True(second.Succeeded, second.FailureMessage);
        Assert.Empty(second.MigrationsApplied);
    }

    [Fact]
    public async Task EmptyDatabase_CreatesTheDirectoryItNeeds()
    {
        var nested = Path.Combine(_directory, "nested", "deeper", "tempo.db");

        var result = await DatabaseStartup.InitialiseAsync(nested);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.True(File.Exists(nested));
    }

    [Fact]
    public async Task EmptyPath_IsRejectedBeforeTouchingTheDisk()
    {
        await Assert.ThrowsAnyAsync<ArgumentException>(() => DatabaseStartup.InitialiseAsync("   "));
    }

    [Fact]
    public async Task UnopenableDatabase_IsReportedAsAFailureRatherThanThrown()
    {
        // A directory is not a database file: opening it fails at the SQLite layer, which is exactly the case
        // where the app must say "no persistence" instead of showing an empty calendar.
        var result = await DatabaseStartup.InitialiseAsync(_directory);

        Assert.False(result.Succeeded);
        Assert.False(result.IsComplete);
        Assert.Null(result.Scan);
        Assert.False(string.IsNullOrWhiteSpace(result.FailureMessage));
        Assert.Empty(DatabaseStartup.DescribeRejections(result));
    }

    [Fact]
    public async Task CorruptRow_IsReportedWithTableIdAndReason_AndValidRowsStayVisible()
    {
        await DatabaseStartup.InitialiseAsync(DatabasePath);
        await SeedEventAsync("00000000-0000-0000-0000-0000000000aa", "2026-06-10 09:00:00", "2026-06-10 10:00:00", tz: "Mars/Olympus_Mons");
        await SeedEventAsync("00000000-0000-0000-0000-0000000000bb", "2026-06-11 09:00:00", "2026-06-11 10:00:00", tz: "UTC");

        var result = await DatabaseStartup.InitialiseAsync(DatabasePath);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.NotNull(result.Scan);
        Assert.Equal(2, result.Scan!.TotalRows);
        Assert.Equal(1, result.Scan.ValidRows);
        var rejection = Assert.Single(result.Scan.Rejected);
        Assert.Equal(RecordRejectionReason.UnknownTimeZone, rejection.Reason);
        Assert.Contains("00000000-0000-0000-0000-0000000000aa", rejection.RecordId, StringComparison.Ordinal);
        Assert.False(result.IsComplete);

        var line = Assert.Single(DatabaseStartup.DescribeRejections(result));
        Assert.Contains("events", line, StringComparison.Ordinal);
        Assert.Contains("UnknownTimeZone", line, StringComparison.Ordinal);
        Assert.Contains("00000000-0000-0000-0000-0000000000aa", line, StringComparison.Ordinal);
        Assert.Contains("Mars/Olympus_Mons", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CorruptRow_IsNotDeletedOrRewrittenByTheScan()
    {
        await DatabaseStartup.InitialiseAsync(DatabasePath);
        await SeedEventAsync("00000000-0000-0000-0000-0000000000cc", "2026-06-10 09:00:00", "2026-06-10 10:00:00", tz: "Nowhere/Special");

        await DatabaseStartup.InitialiseAsync(DatabasePath);
        await DatabaseStartup.InitialiseAsync(DatabasePath);

        Assert.Equal(1, await CountEventsAsync());
        Assert.Equal("Nowhere/Special", await ReadTimeZoneAsync("00000000-0000-0000-0000-0000000000cc"));
    }

    private async Task SeedEventAsync(string id, string start, string end, string tz)
    {
        var factory = new Tempo.Persistence.Sqlite.SqliteConnectionFactory(DatabasePath);
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO calendars (id, name, color_hex, time_zone_id) VALUES ('11111111-1111-1111-1111-111111111111', 'Work', '#3366CC', 'UTC')
            ON CONFLICT(id) DO NOTHING;
            INSERT INTO events (id, calendar_id, title, notes, location, timing_kind, start_utc_ms, end_utc_ms, tz_id,
                                start_date, end_date, revision, created_ms, updated_ms)
            VALUES ($id, '11111111-1111-1111-1111-111111111111', 'Seed', NULL, NULL, 0,
                    $startMs, $endMs, $tz, NULL, NULL, 1, $startMs, $startMs);
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$startMs", DateTimeOffset.Parse(start + "Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$endMs", DateTimeOffset.Parse(end + "Z", System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$tz", tz);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountEventsAsync()
    {
        var factory = new Tempo.Persistence.Sqlite.SqliteConnectionFactory(DatabasePath);
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM events";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> ReadTimeZoneAsync(string id)
    {
        var factory = new Tempo.Persistence.Sqlite.SqliteConnectionFactory(DatabasePath);
        await using var connection = await factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT tz_id FROM events WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        return (string?)await command.ExecuteScalarAsync();
    }
}
