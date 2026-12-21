using System.Diagnostics;
using DbQuery.Firebird;
using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Tests;

public class FbSessionTests
{
    private const string Table = "create table t (id integer not null primary key, s varchar(50))";
    private const string Polish = "Zażółć gęślą jaźń";

    public static TheoryData<int> Ports => [3050, 3055];

    private static async Task<object?> Scalar(FbSession s, string sql) => (await s.ExecuteAsync(sql)).Rows[0][0];

    private static async Task<int> Count(FbSession s) => Convert.ToInt32(await Scalar(s, "select count(*) from t"));

    [Theory, MemberData(nameof(Ports))]
    public async Task Select_ReturnsColumnsAndRows(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port);
        await using var s = await db.OpenSessionAsync();
        var r = await s.ExecuteAsync("select 1 a, 2 a from rdb$database;\r\n");
        Assert.Equal(["A", "A"], r.Columns);
        Assert.Equal([1, 2], Assert.Single(r.Rows));
        Assert.False(r.HasMore);
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task Dml_ReportsRecordsAffected_AndOpensTransaction(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        Assert.False(s.InTransaction);
        await s.ExecuteAsync("insert into t values (1, null)");
        await s.ExecuteAsync("insert into t values (2, 'x')");
        var r = await s.ExecuteAsync("update t set s = 'y'");
        Assert.Equal(2, r.RecordsAffected);
        Assert.Empty(r.Columns);
        Assert.True(s.InTransaction);
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task Rollback_DiscardsChanges(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await s.ExecuteAsync("insert into t values (1, null)");
        await s.RollbackAsync();
        Assert.False(s.InTransaction);
        Assert.Equal(0, await Count(s));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task Commit_IsVisibleToOtherSession(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var a = await db.OpenSessionAsync();
        await using var b = await db.OpenSessionAsync();
        await a.ExecuteAsync("insert into t values (1, null)");
        Assert.Equal(0, await Count(b));
        await a.CommitAsync();
        Assert.Equal(1, await Count(b)); // read committed: same transaction sees it
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task LockConflict_ThrowsImmediately(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table, "insert into t values (1, 'a')");
        await using var a = await db.OpenSessionAsync();
        await using var b = await db.OpenSessionAsync();
        await a.ExecuteAsync("update t set s = 'b'");
        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<FbException>(() => b.ExecuteAsync("update t set s = 'c'"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task ErrorKeepsTransactionOpen(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await s.ExecuteAsync("insert into t values (1, null)");
        await Assert.ThrowsAsync<FbException>(() => s.ExecuteAsync("select x from nope"));
        Assert.True(s.InTransaction);
        Assert.False(s.IsBroken);
        Assert.Equal(1, await Count(s));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task Paging_Returns500ThenRest(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await s.ExecuteAsync("""
            execute block as declare i integer = 0; begin
              while (i < 1201) do begin i = i + 1; insert into t values (:i, null); end
            end
            """);
        var r = await s.ExecuteAsync("select id from t order by id");
        Assert.Equal(500, r.Rows.Count);
        Assert.True(r.HasMore);
        Assert.Equal(501, (await s.FetchMoreAsync())[0][0]);
        Assert.True(s.HasMore);
        var last = await s.FetchMoreAsync();
        Assert.Equal(201, last.Count);
        Assert.Equal(1201, last[^1][0]);
        Assert.False(s.HasMore);
        Assert.Empty(await s.FetchMoreAsync());
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task ExecuteProcedure_ReturnsOutputRow(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8",
            "create procedure p (a integer) returns (b integer) as begin b = a * 2; end");
        await using var s = await db.OpenSessionAsync();
        var r = await s.ExecuteAsync("execute procedure p(21)");
        Assert.Equal(["B"], r.Columns);
        Assert.Equal(42, Assert.Single(r.Rows)[0]);
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task Win1250_PolishTextRoundTrips(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "WIN1250", Table);
        await using var s = await db.OpenSessionAsync("WIN1250");
        await s.ExecuteAsync($"insert into t values (1, '{Polish}')");
        Assert.Equal(Polish, await Scalar(s, "select s from t"));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task NoneCharsetDatabase_ReadWithWin1250_RoundTrips(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "NONE", Table);
        await using var s = await db.OpenSessionAsync("WIN1250");
        await s.ExecuteAsync($"insert into t values (1, '{Polish}')");
        await s.CommitAsync();
        Assert.Equal(Polish, await Scalar(s, "select s from t"));
    }

    [Fact]
    public void DisplayValue_FormatsBinaryBlob()
    {
        Assert.Equal("<BLOB 3 B>", FbSession.DisplayValue(new byte[3]));
        Assert.Null(FbSession.DisplayValue(DBNull.Value));
        Assert.Equal("", FbSession.DisplayValue(""));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task WrongPassword_ExceptionDoesNotContainIt(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port);
        var e = await Assert.ThrowsAnyAsync<Exception>(() => FbSession.OpenAsync(db.Profile(), "wrong-Pa55-xyz"));
        Assert.DoesNotContain("wrong-Pa55-xyz", e.ToString());
    }

    [Theory, InlineData(3050, false), InlineData(3055, true)]
    public async Task CanCancel_DependsOnServerVersion(int port, bool expected)
    {
        await using var db = await TestDatabase.CreateAsync(port);
        await using var s = await db.OpenSessionAsync();
        Assert.Equal(expected, s.CanCancel);
    }

    [Fact]
    public async Task Cancel_AbortsLongQuery()
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        await using var s = await db.OpenSessionAsync();
        var query = Task.Run(() => s.ExecuteAsync(
            "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d"));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        s.Cancel();
        await Assert.ThrowsAnyAsync<Exception>(() => query.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(query.IsCompleted);
        Assert.False(s.IsBroken);
        Assert.Equal(1, await Scalar(s, "select 1 from rdb$database"));
    }

    [Fact]
    public async Task KilledConnection_IsReportedBroken()
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        await using var victim = await db.OpenSessionAsync();
        await victim.ExecuteAsync("select 1 from rdb$database");
        await using var killer = await db.OpenSessionAsync();
        await killer.ExecuteAsync("delete from mon$attachments where mon$attachment_id <> current_connection and mon$system_flag = 0");
        await killer.CommitAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => victim.ExecuteAsync("select 1 from rdb$database"));
        Assert.True(victim.IsBroken);
    }
}
