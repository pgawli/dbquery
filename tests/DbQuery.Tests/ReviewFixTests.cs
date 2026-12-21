using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DbQuery.Connections;
using DbQuery.Firebird;
using DbQuery.Ui;

namespace DbQuery.Tests;

public class ReviewFixTests
{
    private const string Table = "create table t (id integer)";
    public static TheoryData<int> Ports => [3050, 3055];

    private static async Task<int> Count(FbSession s) =>
        Convert.ToInt32((await s.ExecuteAsync("select count(*) from t")).Rows[0][0]);

    private static async Task<MainWindow> Connected(Ui ui, TestDatabase db, string charset = "UTF8")
    {
        var window = ui.Window();
        window.AskPassword = _ => Task.FromResult<string?>(db.Password);
        await window.ConnectAsync(db.Profile(charset));
        Assert.NotNull(window.Session);
        return window;
    }

    [Theory]
    [InlineData(3050, "commit;", 1)]
    [InlineData(3055, "commit;", 1)]
    [InlineData(3055, "/* done */ COMMIT WORK -- ok", 1)]
    [InlineData(3050, "rollback", 0)]
    [InlineData(3055, "Rollback Work;", 0)]
    public async Task TypedCommitOrRollback_EndsTheSessionTransaction(int port, string statement, int visible)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await using var other = await db.OpenSessionAsync();
        await s.ExecuteAsync("insert into t values (1)");

        await s.ExecuteAsync(statement);

        Assert.False(s.InTransaction);
        Assert.Equal(visible, await Count(other));
        Assert.Equal(visible, await Count(s)); // the session is still usable
        await s.CommitAsync();
    }

    [Theory, MemberData(nameof(Ports))]
    public async Task SetTransaction_IsRefused(int port)
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await Assert.ThrowsAsync<NotSupportedException>(() => s.ExecuteAsync("set transaction snapshot"));
    }

    [Theory]
    [InlineData("rollback to a")]
    [InlineData("rollback\nto a")]
    [InlineData("rollback to savepoint a")]
    public async Task RollbackToSavepoint_InScript_KeepsEarlierWork(string rollback)
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        await s.ExecuteAsync("insert into t values (1)");
        await s.ExecuteAsync("savepoint a");
        var r = await FbScriptRunner.RunAsync(s, $"insert into t values (2); {rollback};",
            TestContext.Current.CancellationToken);
        Assert.Null(r.Error);
        Assert.True(s.InTransaction);
        Assert.Equal(1, await Count(s));
    }

    // The provider's script parser does not know SAVEPOINT: the whole script is refused, nothing runs.
    [Fact]
    public async Task ScriptWithSavepoint_RunsNothing()
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var s = await db.OpenSessionAsync();
        var r = await FbScriptRunner.RunAsync(s, "insert into t values (1); savepoint a;",
            TestContext.Current.CancellationToken);
        Assert.NotNull(r.Error);
        Assert.Equal(0, r.Executed);
        Assert.False(s.InTransaction);
    }

    [Fact]
    public Task Script_RunsOnlyTheSelection() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        var editor = window.CurrentTab.Editor;
        editor.Text = "insert into t values (1);\ninsert into t values (2); commit;";
        editor.Select(0, "insert into t values (1);".Length);

        await window.ExecuteAsync(script: true);

        Assert.True(window.Session!.InTransaction);
        Assert.Equal(1, await Count(window.Session));
    });

    [Fact]
    public Task StatementAfterUiCancel_Runs() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        window.CurrentTab.Editor.Text = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d";
        var running = window.ExecuteAsync(false);
        await Task.Delay(500);
        window.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await running;

        await window.Session!.ExecuteAsync("insert into t values (1)");
        await window.CommitAsync();
        Assert.False(window.Session.InTransaction);
    });

    [Fact]
    public Task UnexpectedUiException_IsLogged_NotFatal() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var window = ui.Window();
        Dispatcher.UIThread.Post(() => throw new InvalidOperationException("boom-from-handler"));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("boom-from-handler", window.Messages.Text);
        window.Close();
        await Task.CompletedTask;
    });

    [Fact]
    public Task ChangingServer_ForgetsTheStoredPassword() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var window = ui.Window();
        var profile = new ConnectionProfile(Guid.NewGuid(), "p", "prod", 3050, "db", "SYSDBA", "", "UTF8", true);
        await window.SaveProfileAsync(profile, "s3cret");

        await window.SaveProfileAsync(profile with { Database = "other" }, null);
        Assert.Single(ui.Secrets.Saved);

        await window.SaveProfileAsync(profile with { Host = "test-server" }, null);
        Assert.Empty(ui.Secrets.Saved);
        window.Close();
    });

    [Fact]
    public Task TestButton_DoesNotSendStoredPasswordToAnotherServer() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        var profile = db.Profile() with { SavePassword = true };
        var secrets = new MemorySecrets { Saved = { [profile.Id] = db.Password } };
        var dialog = new ConnectionDialog(profile, secrets, true);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        dialog.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Text == profile.Host).Text = "127.0.0.1";
        var test = dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Testuj połączenie");
        var status = dialog.GetLogicalDescendants().OfType<SelectableTextBlock>().Single();

        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && !test.IsEnabled; i++) await Task.Delay(50);

        Assert.Equal("Wpisz hasło — adres serwera się zmienił.", status.Text);
        dialog.Close();
    });

    [Fact]
    public Task SecondWindow_DoesNotOverwriteProfilesAddedByTheFirst() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var first = ui.Window();
        var second = ui.Window();
        var x = new ConnectionProfile(Guid.NewGuid(), "x", "h", 3050, "db", "u", "", "UTF8", false);
        var y = x with { Id = Guid.NewGuid(), Name = "y" };

        await first.SaveProfileAsync(x, null);
        await second.SaveProfileAsync(y, null);

        Assert.Equal(["x", "y"], new ProfileStore(ui.ProfilesFile).Load().Select(p => p.Name).Order());
        first.Close();
        second.Close();
    });

    [Fact]
    public Task FailedCommit_CanStillBeLeftByDiscarding() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table,
            "insert into t values (1)", "insert into t values (1)");
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        await window.Session!.ExecuteAsync("create unique index u on t (id)");
        window.Choose = (_, buttons) => Task.FromResult(buttons[0] == "Commit" ? 0 : 1);

        Assert.True(await window.LeaveSessionAsync());
        Assert.Null(window.Session);
        window.Close();
    });

    [Fact]
    public Task ConnectionLostDuringCommit_SaysTheOutcomeIsUnknown() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", Table);
        await using var ui = new Ui();
        var window = await Connected(ui, db);
        await window.Session!.ExecuteAsync("insert into t values (1)");
        await using (var killer = await db.OpenSessionAsync())
        {
            await killer.ExecuteAsync("delete from mon$attachments where mon$attachment_id <> current_connection and mon$system_flag = 0");
            await killer.CommitAsync();
        }
        var shown = new List<string>();
        window.Choose = (message, _) => { shown.Add(message); return Task.FromResult(0); };

        await window.CommitAsync();

        Assert.Null(window.Session);
        Assert.Contains("Nie wiadomo, czy zmiany zostały zatwierdzone", Assert.Single(shown));
        window.Close();
    });

    [Theory]
    [InlineData(3050, "UTF8", true)]
    [InlineData(3055, "UTF8", true)]
    [InlineData(3055, "WIN1250", false)]
    public Task ConnectingToNoneDatabaseWithUtf8_Warns(int port, string charset, bool warns) => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(port, "NONE");
        await using var ui = new Ui();
        var window = await Connected(ui, db, charset);
        Assert.Equal(warns, (window.Messages.Text ?? "").Contains("charset NONE"));
    });
}
