using DbQuery.Firebird;

namespace DbQuery.Tests;

public class FbMetadataTests
{
    public static TheoryData<int> Ports => [3050, 3055];

    private static readonly string[] Schema =
    [
        "create table klient (id integer not null, nazwa varchar(20), saldo numeric(10,2), opis blob sub_type text)",
        "create view v_klient as select id, nazwa from klient",
        "create procedure p (a integer) returns (b varchar(20)) as begin b = 'x'; suspend; end",
    ];

    [Theory, MemberData(nameof(Ports))]
    public async Task Loads_TablesViewsProcedures_WithoutSystemObjects(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Schema);
        await using var s = await db.OpenSessionAsync();
        var objects = await s.LoadMetadataAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            [(DbObjectKind.Table, "KLIENT"), (DbObjectKind.View, "V_KLIENT"), (DbObjectKind.Procedure, "P")],
            objects.Select(o => (o.Kind, o.Name)));
        Assert.Equal(
            [new("ID", "INTEGER", false), new("NAZWA", "VARCHAR(20)", false), new("SALDO", "NUMERIC(10,2)", false),
             new("OPIS", "BLOB SUB_TYPE TEXT", false)],
            objects[0].Columns);
        Assert.Equal([new("A", "INTEGER", false), new("B", "VARCHAR(20)", true)], objects[2].Columns);
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task DoesNotStartUserTransaction(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Schema);
        await using var s = await db.OpenSessionAsync();
        await s.LoadMetadataAsync(TestContext.Current.CancellationToken);
        Assert.False(s.InTransaction);
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task LoadMetadata_WhileUserTransactionOpen_Works(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Schema);
        await using var s = await db.OpenSessionAsync();
        await s.ExecuteAsync("insert into klient (id) values (1)");
        Assert.Equal(3, (await s.LoadMetadataAsync(TestContext.Current.CancellationToken)).Count);
        Assert.True(s.InTransaction);
    }

    [Fact]
    public async Task PackagedProcedures_AreNotListed()
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8",
            "create package pk as begin procedure q; end",
            "recreate package body pk as begin procedure q as begin end end");
        await using var s = await db.OpenSessionAsync();
        Assert.Empty(await s.LoadMetadataAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("KLIENT", "KLIENT")]
    [InlineData("Klient", "\"Klient\"")]
    [InlineData("A B", "\"A B\"")]
    [InlineData("ORDER", "\"ORDER\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    public void Quote_OnlyWhenNeeded(string name, string expected) => Assert.Equal(expected, FbMetadata.Quote(name));

    [Fact]
    public void SelectFor_QuotesTheName() =>
        Assert.Equal("SELECT * FROM \"Klient\"", FbMetadata.SelectFor(new(DbObjectKind.Table, "Klient", [])));
}
