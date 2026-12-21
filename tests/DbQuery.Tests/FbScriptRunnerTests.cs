using DbQuery.Firebird;

namespace DbQuery.Tests;

public class FbScriptRunnerTests
{
    public static TheoryData<int> Ports => [3050, 3055];

    private const string Table = "create table t (a integer not null)";

    [Theory, MemberData(nameof(Ports))]
    public async Task SetTerm_CreatesProcedure(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port);
        await using var s = await db.OpenSessionAsync();
        var r = await FbScriptRunner.RunAsync(s, """
            create table t (a integer);
            COMMIT;
            SET TERM ^ ;
            create procedure p as begin
              insert into t values (1);
              insert into t values (2);
            end^
            SET TERM ; ^
            """, TestContext.Current.CancellationToken);
        Assert.Null(r.Error);
        await s.CommitAsync();
        await s.ExecuteAsync("execute procedure p");
        Assert.Equal(2, Convert.ToInt32((await s.ExecuteAsync("select count(*) from t")).Rows[0][0]));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task StopsAtFirstError(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        var r = await FbScriptRunner.RunAsync(s,
            "insert into t values (1); insert into nope values (2); insert into t values (3);",
            TestContext.Current.CancellationToken);
        Assert.Equal((1, 3), (r.Executed, r.Total));
        Assert.NotNull(r.Error);
        Assert.Contains("nope", r.FailedStatement);
        Assert.Equal(1, Convert.ToInt32((await s.ExecuteAsync("select count(*) from t")).Rows[0][0]));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task ExtractedHeader_IsAccepted(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port);
        await using var s = await db.OpenSessionAsync();
        var r = await FbScriptRunner.RunAsync(s, "SET SQL DIALECT 3; SET NAMES WIN1250; create table t(a int);",
            TestContext.Current.CancellationToken);
        Assert.Null(r.Error);
        Assert.Equal((3, 3), (r.Executed, r.Total));
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task CommitInScript_CommitsSessionTransaction(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await using var other = await db.OpenSessionAsync();
        var r = await FbScriptRunner.RunAsync(s, "insert into t values (1); commit;", TestContext.Current.CancellationToken);
        Assert.Null(r.Error);
        Assert.False(s.InTransaction);
        Assert.Equal(1, Convert.ToInt32((await other.ExecuteAsync("select count(*) from t")).Rows[0][0]));
    }

    [Theory]
    [InlineData("insert into t values (1); connect 'x.fdb' user 'a' password 'b';")]
    [InlineData("insert into t values (1); create database 'x.fdb';")]
    [InlineData("insert into t values (1); drop database;")]
    public async Task ConnectionStatements_AreRefused(string script)
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        var r = await FbScriptRunner.RunAsync(s, script, TestContext.Current.CancellationToken);
        Assert.NotNull(r.Error);
        Assert.Equal(1, r.Executed);
        Assert.Equal(1, Convert.ToInt32((await s.ExecuteAsync("select count(*) from t")).Rows[0][0]));
    }
}
