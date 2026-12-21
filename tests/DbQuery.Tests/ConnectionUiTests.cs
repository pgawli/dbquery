using Avalonia.Controls;

namespace DbQuery.Tests;

public class ConnectionUiTests
{
    private static readonly string[] Schema =
        ["create table klient (id integer not null, nazwa varchar(20))", "create view v_klient as select id from klient"];

    [Fact]
    public Task SaveProfile_PutsPasswordOnlyInSecretStore_AndDeleteRemovesIt() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var window = ui.Window();
        var profile = new Connections.ConnectionProfile(Guid.NewGuid(), "a", "h", 3050, "db", "u", "", "UTF8", true);

        await window.SaveProfileAsync(profile, "s3cret-Pa55");
        Assert.Equal("s3cret-Pa55", ui.Secrets.Saved[profile.Id]);
        Assert.DoesNotContain("s3cret-Pa55", File.ReadAllText(ui.ProfilesFile));

        await window.SaveProfileAsync(profile with { Name = "b" }, null); // edit without retyping keeps it
        Assert.Equal("s3cret-Pa55", ui.Secrets.Saved[profile.Id]);

        await window.SaveProfileAsync(profile with { SavePassword = false }, null);
        Assert.Empty(ui.Secrets.Saved);

        await window.SaveProfileAsync(profile, "s3cret-Pa55");
        await window.DeleteProfileAsync(profile);
        Assert.Empty(ui.Secrets.Saved);
        Assert.Equal("[]", File.ReadAllText(ui.ProfilesFile).Trim());
        window.Close();
    });

    [Theory, InlineData(3050), InlineData(3055)]
    public Task Connect_AsksForMissingPassword_SavesIt_AndFillsTree(int port) => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(port, "UTF8", Schema);
        await using var ui = new Ui();
        var window = ui.Window();
        var asked = 0;
        window.AskPassword = _ => { asked++; return Task.FromResult<string?>(db.Password); };
        var profile = db.Profile() with { SavePassword = true };

        await window.ConnectAsync(profile);

        Assert.Equal(1, asked);
        Assert.NotNull(window.Session);
        Assert.Equal(db.Password, ui.Secrets.Saved[profile.Id]);
        var groups = window.ObjectTree.Items.Cast<TreeViewItem>().Select(i => (string)i.Header!);
        Assert.Equal(["Tabele (1)", "Widoki (1)", "Procedury (0)"], groups);
        Ui.Screenshot(window, $"connected-{port}");
        Assert.True(await window.LeaveSessionAsync());
        Assert.Null(window.Session);
        Assert.Empty(window.ObjectTree.Items);
        window.Close();
    });

    [Fact]
    public Task Connect_WrongPassword_ShowsError_AndSavesNothing() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        await using var ui = new Ui();
        var window = ui.Window();
        var shown = new List<string>();
        window.Choose = (message, _) => { shown.Add(message); return Task.FromResult(0); };
        window.AskPassword = _ => Task.FromResult<string?>("wrong-Pa55");

        await window.ConnectAsync(db.Profile() with { SavePassword = true });

        Assert.Null(window.Session);
        Assert.Single(shown);
        Assert.DoesNotContain("wrong-Pa55", shown[0]);
        Assert.Empty(ui.Secrets.Saved);
        window.Close();
    });
}
