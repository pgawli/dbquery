using DbQuery.Connections;
using DbQuery.Firebird;
using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Tests;

/// <summary>Temporary database on a local Firebird server; dropped on dispose.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    public required string Path { get; init; }
    public required int Port { get; init; }
    public required string Password { get; init; }
    public required string ConnectionString { get; init; }

    public static async Task<TestDatabase> CreateAsync(int port, string charset = "UTF8", params string[] schemaSql)
    {
        var password = Environment.GetEnvironmentVariable("KANTOR_TEST_FB_PASSWORD")
            ?? throw new InvalidOperationException("Set KANTOR_TEST_FB_PASSWORD (SYSDBA password of the local servers).");
        var dir = Environment.GetEnvironmentVariable("DBQUERY_TEST_DIR")
            ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "dbquery-tests");
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, Guid.NewGuid().ToString("N") + ".fdb");

        var db = new TestDatabase
        {
            Path = path,
            Port = port,
            Password = password,
            ConnectionString = new FbConnectionStringBuilder
            {
                DataSource = "localhost",
                Port = port,
                Database = path,
                UserID = "SYSDBA",
                Password = password,
                Charset = charset,
                Pooling = false,
            }.ToString(),
        };
        await FbConnection.CreateDatabaseAsync(db.ConnectionString);

        if (schemaSql.Length > 0)
        {
            await using var c = new FbConnection(db.ConnectionString);
            await c.OpenAsync();
            // Autocommit per statement: Firebird applies DDL only on commit.
            foreach (var sql in schemaSql)
            {
                await using var cmd = new FbCommand(sql, c);
                await cmd.ExecuteNonQueryAsync();
            }
        }
        return db;
    }

    public ConnectionProfile Profile(string charset = "UTF8") =>
        new(Guid.NewGuid(), "test", "localhost", Port, Path, "SYSDBA", "", charset, false);

    public Task<FbSession> OpenSessionAsync(string charset = "UTF8") => FbSession.OpenAsync(Profile(charset), Password);

    public async ValueTask DisposeAsync()
    {
        FbConnection.ClearAllPools();
        await FbConnection.DropDatabaseAsync(ConnectionString);
    }
}
