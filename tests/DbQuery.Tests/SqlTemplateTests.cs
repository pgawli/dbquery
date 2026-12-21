using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DbQuery.Firebird;
using FirebirdSql.Data.FirebirdClient;

namespace DbQuery.Tests;

public class SqlTemplateTests
{
    private static readonly DbObject Klient = new(DbObjectKind.Table, "KLIENT",
    [
        new("ID", "INTEGER", false, IsKey: true),
        new("Nazwa", "VARCHAR(20)", false),
        new("DLUGOSC", "INTEGER", false, IsComputed: true),
        new("OPIS", "BLOB SUB_TYPE TEXT", false),
    ]);

    private static string Sql(DbObject o, SqlTemplate template) => FbMetadata.Script(o, template).ReplaceLineEndings("\n");

    [Fact]
    public void Select_ListsEveryColumn() => Assert.Equal(
        "SELECT ID, \"Nazwa\", DLUGOSC, OPIS\nFROM KLIENT", Sql(Klient, SqlTemplate.Select));

    [Fact]
    public void Insert_SkipsComputedColumns() => Assert.Equal(
        "INSERT INTO KLIENT (ID, \"Nazwa\", OPIS)\nVALUES (:ID, :\"Nazwa\", :OPIS)", Sql(Klient, SqlTemplate.Insert));

    [Fact]
    public void Update_SetsNonKeyColumns_WhereKey() => Assert.Equal(
        "UPDATE KLIENT\nSET \"Nazwa\" = :\"Nazwa\",\n    OPIS = :OPIS\nWHERE ID = :ID", Sql(Klient, SqlTemplate.Update));

    [Fact]
    public void Delete_WhereKey() => Assert.Equal("DELETE FROM KLIENT\nWHERE ID = :ID", Sql(Klient, SqlTemplate.Delete));

    [Fact]
    public void WithoutKey_WhereUsesAllComparableColumns()
    {
        var view = new DbObject(DbObjectKind.View, "V", [new("A", "INTEGER", false), new("B", "BLOB", false), new("C", "DATE", false)]);
        Assert.Equal("DELETE FROM V\nWHERE A = :A\n  AND C = :C", Sql(view, SqlTemplate.Delete));
    }

    [Fact]
    public void NeverWithoutWhere()
    {
        var blobs = new DbObject(DbObjectKind.Table, "B", [new("X", "BLOB", false)]);
        Assert.Equal("DELETE FROM B\nWHERE :WARUNEK", Sql(blobs, SqlTemplate.Delete));
        Assert.EndsWith("WHERE :WARUNEK", Sql(blobs, SqlTemplate.Update));
    }

    [Fact]
    public void Procedure_SelectAndExecute_PassInputs()
    {
        var proc = new DbObject(DbObjectKind.Procedure, "LICZ",
        [
            new("A", "INTEGER", false), new("B", "DATE", false),
            new("ILE", "INTEGER", true), new("Opis", "VARCHAR(9)", true),
        ]);
        Assert.Equal("SELECT ILE, \"Opis\"\nFROM LICZ(:A, :B)", Sql(proc, SqlTemplate.Select));
        Assert.Equal("EXECUTE PROCEDURE LICZ(:A, :B)", Sql(proc, SqlTemplate.Execute));
    }

    [Fact]
    public void Procedure_WithoutInputs_HasNoParentheses()
    {
        var proc = new DbObject(DbObjectKind.Procedure, "P", [new("R", "INTEGER", true)]);
        Assert.Equal("SELECT R\nFROM P", Sql(proc, SqlTemplate.Select));
        Assert.Equal("EXECUTE PROCEDURE P", Sql(proc, SqlTemplate.Execute));
    }

    [Fact]
    public async Task GeneratedProcedureCalls_RunOnTheServer()
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8",
            "create procedure dwa (a integer) returns (b integer) as begin b = a * 2; suspend; end",
            "create procedure bez returns (r integer) as begin r = 7; suspend; end",
            "create procedure nic as begin end");
        await using var s = await db.OpenSessionAsync();
        var procs = (await s.LoadMetadataAsync(TestContext.Current.CancellationToken)).ToDictionary(o => o.Name);

        async Task<object?> Run(string name, SqlTemplate template, string value = "21") =>
            (await s.ExecuteAsync(FbMetadata.Script(procs[name], template).Replace(":A", value))).Rows.SingleOrDefault()?[0];

        Assert.Equal(42, await Run("DWA", SqlTemplate.Select));
        Assert.Equal(42, await Run("DWA", SqlTemplate.Execute));
        Assert.Equal(7, await Run("BEZ", SqlTemplate.Select));
        Assert.Equal(7, await Run("BEZ", SqlTemplate.Execute));
        Assert.Null(await Run("NIC", SqlTemplate.Execute));
        await Assert.ThrowsAsync<FbException>(() => Run("DWA", SqlTemplate.Execute, ":A")); // unedited marker
    }

    [Fact]
    public async Task Metadata_MarksKeyAndComputedColumns_AndUneditedScriptsCannotRun()
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8",
            "create table klient (id integer not null, rok integer not null, nazwa varchar(20), " +
            "dlugosc computed by (char_length(nazwa)), primary key (id, rok))",
            "insert into klient (id, rok, nazwa) values (1, 2026, 'a')");
        await using var s = await db.OpenSessionAsync();
        var table = Assert.Single(await s.LoadMetadataAsync(TestContext.Current.CancellationToken));

        Assert.Equal(["ID", "ROK"], table.Columns.Where(c => c.IsKey).Select(c => c.Name));
        Assert.Equal(["DLUGOSC"], table.Columns.Where(c => c.IsComputed).Select(c => c.Name));
        foreach (var template in new[] { SqlTemplate.Insert, SqlTemplate.Update, SqlTemplate.Delete })
            await Assert.ThrowsAsync<FbException>(() => s.ExecuteAsync(FbMetadata.Script(table, template)));
        await s.ExecuteAsync(FbMetadata.Script(table, SqlTemplate.Select));
        await s.ExecuteAsync(FbMetadata.Script(table, SqlTemplate.Delete).Replace(":ID", "1").Replace(":ROK", "2026"));
    }

    [Fact]
    public Task TableAndViewNodes_HaveScriptMenu_ThatWritesIntoTheEditor() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8",
            "create table klient (id integer not null primary key)", "create view v_klient as select id from klient",
            "create procedure p as begin end",
            "create procedure q (a integer) returns (r integer) as begin r = a; suspend; end");
        await using var ui = new Ui();
        var window = ui.Window();
        window.AskPassword = _ => Task.FromResult<string?>(db.Password);
        await window.ConnectAsync(db.Profile());
        var groups = window.ObjectTree.Items.Cast<TreeViewItem>().ToList();
        TreeViewItem Node(int group) => (TreeViewItem)groups[group].Items[0]!;

        var menu = Node(0).ContextMenu!.Items.Cast<MenuItem>().ToList();
        Assert.Equal(["Skrypt SELECT", "Skrypt INSERT", "Skrypt UPDATE", "Skrypt DELETE"], menu.Select(m => (string)m.Header!));
        Assert.NotNull(Node(1).ContextMenu);
        List<MenuItem> ProcedureMenu(int index) =>
            ((TreeViewItem)groups[2].Items[index]!).ContextMenu!.Items.Cast<MenuItem>().ToList();
        Assert.Equal(["Skrypt SELECT", "Skrypt EXECUTE PROCEDURE"], ProcedureMenu(1).Select(m => (string)m.Header!));
        Assert.All(ProcedureMenu(1), m => Assert.True(m.IsEnabled));
        Assert.False(ProcedureMenu(0)[0].IsEnabled); // P returns nothing, so there is nothing to select
        Assert.True(ProcedureMenu(0)[1].IsEnabled);
        ProcedureMenu(1)[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("EXECUTE PROCEDURE Q(:A)", window.CurrentTab.Editor.SelectedText);

        menu[3].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("DELETE FROM KLIENT\nWHERE ID = :ID", window.CurrentTab.Editor.SelectedText.ReplaceLineEndings("\n"));

        Node(0).ContextMenu!.Open(Node(0));
        Dispatcher.UIThread.RunJobs();
        Ui.Screenshot(window, "menu");
        Node(0).ContextMenu!.Close();
        window.CurrentTab.Editor.Text = "";
        window.Close();
    });
}
