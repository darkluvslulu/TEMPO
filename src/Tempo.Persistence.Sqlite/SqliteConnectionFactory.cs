using Microsoft.Data.Sqlite;

namespace Tempo.Persistence.Sqlite;

public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    // Microsoft.Data.Sqlite.Core does not select a native provider itself; we do, once per process.
    // The native engine comes from the SourceGear.sqlite3 package (see docs/DEPENDENCIES.md).
    static SqliteConnectionFactory() => SQLitePCL.Batteries_V2.Init();

    /// <summary>The database file this factory opens; used for backup naming and recovery.</summary>
    public string DatabasePath { get; }

    public SqliteConnectionFactory(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        DatabasePath = Path.GetFullPath(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            ForeignKeys = true
        }.ToString();
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);
        await using var cmd = connection.CreateCommand();
        // busy_timeout makes a concurrent writer wait instead of failing instantly with SQLITE_BUSY;
        // the WAL journal lets readers proceed while a writer holds the write lock.
        cmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await cmd.ExecuteNonQueryAsync(ct);
        return connection;
    }
}
