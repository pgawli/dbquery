using DbQuery.Editor;
using DbQuery.Firebird;

namespace DbQuery.Tests;

public class SqlCompletionTests
{
    private static readonly DbObject[] Objects =
    [
        new(DbObjectKind.Table, "KLIENT", [new("ID", "INTEGER", false), new("NAZWA", "VARCHAR(20)", false)]),
        new(DbObjectKind.Table, "Zamówienia", [new("Kwota", "INTEGER", false)]),
    ];

    // '|' marks the caret
    private static IReadOnlyList<string> Suggest(string text) =>
        SqlCompletion.Suggest(text.Replace("|", ""), text.IndexOf('|'), Objects);

    [Fact]
    public void Prefix_MatchesKeywordsAndObjects()
    {
        Assert.Contains("SELECT", Suggest("sel|"));
        Assert.Equal(["KLIENT"], Suggest("select * from kli|"));
        Assert.Equal(["\"Zamówienia\""], Suggest("select * from zam|"));
    }

    [Fact]
    public void TableDot_ListsColumns() => Assert.Equal(["ID", "NAZWA"], Suggest("select klient.|"));

    [Fact]
    public void ColumnPrefix_AfterDot_Filters() => Assert.Equal(["NAZWA"], Suggest("select klient.na|"));

    [Theory]
    [InlineData("select k.| from klient k")]
    [InlineData("select k.| from klient as k where 1=1")]
    [InlineData("update klient k set k.|")]
    [InlineData("select k.| from \"Zamówienia\" z join klient k on 1=1")]
    public void AliasDot_ListsColumns_EvenWhenFromIsAfterCaret(string sql) =>
        Assert.Equal(["ID", "NAZWA"], Suggest(sql));

    [Fact]
    public void QuotedTableAlias_ListsColumns() =>
        Assert.Equal(["\"Kwota\""], Suggest("select z.| from \"Zamówienia\" z"));

    [Fact]
    public void UnknownAlias_ReturnsEmpty() => Assert.Empty(Suggest("select x.| from klient k"));
}
