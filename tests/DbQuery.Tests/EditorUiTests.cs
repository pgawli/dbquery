using DbQuery.Ui;

namespace DbQuery.Tests;

public class EditorUiTests
{
    private const string Table = "create table t (id integer)";

    private static async Task<MainWindow> Connected(Ui ui, TestDatabase db)
    {
        var window = ui.Window();
        window.AskPassword = _ => Task.FromResult<string?>(db.Password);
        await window.ConnectAsync(db.Profile());
        Assert.NotNull(window.Session);
        return window;
    }

    private static async Task Execute(MainWindow window, string sql, bool script = false)
    {
        window.CurrentTab.Editor.Text = sql;
        await window.ExecuteAsync(script);
    }

    private static int Rows(MainWindow window) => window.Results.ItemsSource!.Cast<object?[]>().Count();

    private static async Task<int> CountCommitted(TestDatabase db)
    {
        await using var s = await db.OpenSessionAsync();
        return Convert.ToInt32((await s.ExecuteAsync("select count(*) from t")).Rows[0][0]);
    }

    private static async Task<bool> WaitClosed(MainWindow window)
    {
        for (var i = 0; i < 100 && window.IsVisible; i++) await Task.Delay(50);
        return !window.IsVisible;
    }

    [Theory, InlineData(3050), InlineData(3055)]
    public Task Run_ShowsRows_LoadsMore_AndRunsOnlyTheSelection(int port) => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var ui = new Ui();
        var window = await Connected(ui, db);

        await Execute(window, "execute block as declare i integer = 0; begin while (i < 700) do begin i = i + 1; insert into t values (:i); end end");
        Assert.True(window.TransactionBadge.IsVisible);

        await Execute(window, "select id, null as pusto, 'Zażółć' as tekst from t order by id");
        Assert.Equal(500, Rows(window));
        Assert.Equal(["ID", "PUSTO", "TEKST"], window.Results.Columns.Select(c => (string)c.Header));
        Assert.False(window.EmptyHint.IsVisible);
        Assert.True(window.MoreButton.IsVisible);
        Ui.Screenshot(window, $"results-{port}");
        await window.LoadMoreAsync();
        Assert.Equal(700, Rows(window));
        Assert.False(window.MoreButton.IsVisible);

        window.CurrentTab.Editor.Text = "select 1 from rdb$database\nselect 2, 3 from rdb$database";
        window.CurrentTab.Editor.Select(27, 29);
        await window.ExecuteAsync(false);
        Assert.Equal(2, window.Results.Columns.Count);

        await window.RollbackAsync();
        Assert.False(window.TransactionBadge.IsVisible);
        window.Choose = (_, _) => Task.FromResult(1); // discard the unsaved tab
        window.Close();
        Assert.True(await WaitClosed(window));
    });

    [Fact]
    public Task SqlError_GoesToMessages_WithoutADialog() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        await Execute(window, "select nope from t");
        Assert.Contains("NOPE", window.Messages.Text);
        await Execute(window, "insert into t values (1); insert into t values (2);", script: true);
        Assert.Contains("2 z 2", window.Messages.Text);
        await window.CommitAsync();
        Assert.Equal(2, await CountCommitted(db));
    });

    [Theory, InlineData(2, 0, false), InlineData(-1, 0, false), InlineData(0, 1, true), InlineData(1, 0, true)]
    public Task Close_WithOpenTransaction_HonoursTheAnswer(int answer, int committed, bool closes) => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        await Execute(window, "insert into t values (1)");
        var asked = new List<string[]>();
        window.Choose = (_, buttons) =>
        {
            asked.Add(buttons);
            return Task.FromResult(buttons[0] == "Commit" ? answer : 1); // other dialog: discard the unsaved tab
        };

        window.Close();

        Assert.Equal(closes, await WaitClosed(window));
        Assert.Contains(asked, b => b.SequenceEqual(["Commit", "Rollback", "Anuluj"]));
        Assert.Equal(committed, await CountCommitted(db));
        if (!closes) Assert.True(window.Session!.InTransaction);
    });

    [Theory, InlineData(3050), InlineData(3055)]
    public Task Close_WhenCommitFails_KeepsWindowAndTransaction(int port) => Ui.Run(async () =>
    {
        // The unique index is only built at commit, so the commit itself fails.
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table,
            "insert into t values (1)", "insert into t values (1)");
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        await Execute(window, "create unique index u on t (id)");
        var errors = new List<string>();
        window.Choose = (message, buttons) =>
        {
            if (buttons[0] == "Zostań") errors.Add(message);
            return Task.FromResult(buttons[0] is "Commit" or "Zostań" ? 0 : 1);
        };

        window.Close();
        for (var i = 0; i < 100 && errors.Count == 0; i++) await Task.Delay(50);

        Assert.Single(errors);
        Assert.True(window.IsVisible);
        Assert.True(window.Session!.InTransaction);
        await window.RollbackAsync();
    });

    [Fact]
    public Task Close_WithUnsavedTab_CanBeCancelled() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var window = ui.Window();
        window.CurrentTab.Editor.Text = "select 1";
        window.Choose = (_, _) => Task.FromResult(-1); // dialog closed with X
        window.Close();
        Assert.False(await WaitClosed(window));
    });

    [Fact]
    public Task InsertSql_SelectsTheInsertedText() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var window = ui.Window();
        window.CurrentTab.Editor.Text = "select 1";
        window.InsertSql("SELECT * FROM KLIENT");
        Assert.Equal("SELECT * FROM KLIENT", window.CurrentTab.Editor.SelectedText);
        Assert.StartsWith("select 1", window.CurrentTab.Editor.Text);
        await Task.CompletedTask;
    });
}
