using DbQuery.Connections;
using DbQuery.Firebird;
using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Tests;

/// <summary>Temporary database on a local Firebird server; dropped on dispose.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private static string Host => Environment.GetEnvironmentVariable("DBQUERY_TEST_HOST") ?? "localhost";

    public required string Path { get; init; }
    public required int Port { get; init; }
    public required string Password { get; init; }
    public required string ConnectionString { get; init; }

    public static async Task<TestDatabase> CreateAsync(int port, string charset = "UTF8", params string[] schemaSql)
    {
        // Opt-in: these tests have twice brought down a local Firebird 2.0.7 SuperServer.
        if (port == 3050 && Environment.GetEnvironmentVariable("DBQUERY_TEST_FB2") != "1")
            Assert.Skip("Set DBQUERY_TEST_FB2=1 to test against Firebird 2.0 on port 3050 (it can crash that server).");

        var password = Environment.GetEnvironmentVariable("KANTOR_TEST_FB_PASSWORD")
            ?? throw new InvalidOperationException("Set KANTOR_TEST_FB_PASSWORD (SYSDBA password of the local servers).");
        var dir = Environment.GetEnvironmentVariable("DBQUERY_TEST_DIR")
            ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "dbquery-tests");
        // DBQUERY_TEST_HOST points the tests at servers on another machine (e.g. Windows seen from WSL);
        // DBQUERY_TEST_DIR is then a folder on that machine.
        if (Host == "localhost") Directory.CreateDirectory(dir);
        var path = dir + (dir.Contains('\\') ? "\\" : "/") + Guid.NewGuid().ToString("N") + ".fdb";

        var db = new TestDatabase
        {
            Path = path,
            Port = port,
            Password = password,
            ConnectionString = new FbConnectionStringBuilder
            {
                DataSource = Host,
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
        new(Guid.NewGuid(), "test", Host, Port, Path, "SYSDBA", "", charset, false);

    public Task<FbSession> OpenSessionAsync(string charset = "UTF8") => FbSession.OpenAsync(Profile(charset), Password);

    public async ValueTask DisposeAsync()
    {
        FbConnection.ClearAllPools();
        await FbConnection.DropDatabaseAsync(ConnectionString);
    }
}
