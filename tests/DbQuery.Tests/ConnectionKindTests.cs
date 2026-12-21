using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using DbQuery.Connections;
using DbQuery.Ui;

namespace DbQuery.Tests;

public class ConnectionKindTests
{
    private static readonly Color Red = Color.Parse("#B91C1C"), Blue = Color.Parse("#1D4ED8");

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    private static Button ButtonNamed(Window window, string content) =>
        window.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == content);

    private static ConnectionProfile Profile() =>
        new(Guid.NewGuid(), "p", "localhost", 3055, "db", "SYSDBA", "", "UTF8", true);

    [Fact]
    public void ProfileFile_KeepsKindAndColor_AndOldFilesStillLoad()
    {
        var file = Path.GetTempFileName();
        try
        {
            var p = Profile() with { Kind = ConnectionKind.Staging, Color = "#1D4ED8" };
            new ProfileStore(file).Save([p]);
            Assert.Contains("\"Staging\"", File.ReadAllText(file));
            Assert.Equal([p], new ProfileStore(file).Load());

            File.WriteAllText(file, """
                [{"Id":"0f8fad5b-d9cb-469f-a165-70867728950e","Name":"old","Host":"h","Port":3050,"Database":"d",
                  "User":"u","Role":"","Charset":"UTF8","SavePassword":true}]
                """);
            var old = Assert.Single(new ProfileStore(file).Load());
            Assert.Equal((ConnectionKind.Unspecified, null), (old.Kind, old.Color));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public Task Dialog_AskEveryTime_TakesNoPassword_AndPromptsForTheTest() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        var owner = new Window();
        owner.Show();
        var dialog = new ConnectionDialog(db.Profile() with { SavePassword = true }, new MemorySecrets(), true);
        var asked = 0;
        dialog.AskPassword = _ => { asked++; return Task.FromResult<string?>(db.Password); };
        var closed = dialog.ShowDialog<ConnectionDialog.Result?>(owner);
        Dispatcher.UIThread.RunJobs();
        var password = Named<TextBox>(dialog, "Password");
        password.Text = "typed-before-ticking";

        Named<CheckBox>(dialog, "AskEveryTime").IsChecked = true;
        Assert.False(password.IsEnabled);

        var test = ButtonNamed(dialog, "Testuj połączenie");
        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && !test.IsEnabled; i++) await Task.Delay(50);
        Assert.Equal(1, asked);
        Assert.Equal("Połączenie działa.", dialog.GetLogicalDescendants().OfType<SelectableTextBlock>().Single().Text);

        ButtonNamed(dialog, "Zapisz").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var result = (await closed)!;
        Assert.False(result.Profile.SavePassword);
        Assert.Null(result.Password);
        owner.Close();
    });

    [Fact]
    public Task Dialog_ReturnsChosenKindAndColor() => Ui.Run(async () =>
    {
        var owner = new Window();
        owner.Show();
        var dialog = new ConnectionDialog(Profile(), new MemorySecrets(), true);
        var closed = dialog.ShowDialog<ConnectionDialog.Result?>(owner);
        Dispatcher.UIThread.RunJobs();

        Named<ComboBox>(dialog, "Kind").SelectedItem = ConnectionKind.Production;
        var color = Named<ComboBox>(dialog, "TabColor");
        Assert.Equal(0, color.SelectedIndex); // "by kind" unless chosen
        color.SelectedIndex = 4;
        Ui.Screenshot(dialog, "dialog-kind");

        ButtonNamed(dialog, "Zapisz").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var profile = (await closed)!.Profile;
        Assert.Equal((ConnectionKind.Production, "#1D4ED8"), (profile.Kind, profile.Color));
        owner.Close();
    });

    [Fact]
    public Task Dialog_EditAndSaveUnchanged_KeepsKindColorAndAsking() => Ui.Run(async () =>
    {
        var owner = new Window();
        owner.Show();
        var existing = Profile() with { Kind = ConnectionKind.Staging, Color = "#123456", SavePassword = false };
        var dialog = new ConnectionDialog(existing, new MemorySecrets(), true);
        var closed = dialog.ShowDialog<ConnectionDialog.Result?>(owner);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Własny", ((ColorChoice)Named<ComboBox>(dialog, "TabColor").SelectedItem!).Label);
        Assert.True(Named<CheckBox>(dialog, "AskEveryTime").IsChecked);

        ButtonNamed(dialog, "Zapisz").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var result = (await closed)!;
        Assert.Equal(existing, result.Profile);
        Assert.Null(result.Password);
        owner.Close();
    });

    [Fact]
    public Task Dialog_TestWithNoPasswordAnywhere_AsksForIt() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        var owner = new Window();
        owner.Show();
        var dialog = new ConnectionDialog(db.Profile() with { SavePassword = true }, new MemorySecrets(), true);
        var asked = 0;
        dialog.AskPassword = _ => { asked++; return Task.FromResult<string?>(db.Password); };
        var closed = dialog.ShowDialog<ConnectionDialog.Result?>(owner);
        Dispatcher.UIThread.RunJobs();

        var test = ButtonNamed(dialog, "Testuj połączenie");
        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && !test.IsEnabled; i++) await Task.Delay(50);
        Assert.Equal(1, asked);
        Assert.Equal("Połączenie działa.", dialog.GetLogicalDescendants().OfType<SelectableTextBlock>().Single().Text);

        dialog.Close();
        await closed;
        owner.Close();
    });

    [Fact]
    public Task ConnectedWindow_ShowsKind_AndColorsEveryTab_UntilDisconnected() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        await using var ui = new Ui();
        var window = ui.Window();
        var asked = 0;
        window.AskPassword = _ => { asked++; return Task.FromResult<string?>(db.Password); };
        var profile = db.Profile() with { Kind = ConnectionKind.Production, Name = "Kadry" };
        await window.SaveProfileAsync(profile, null);

        await window.ConnectAsync(profile);
        Assert.True(window.KindBadge.IsVisible);
        Assert.Equal("PRODUCTION", window.KindText.Text);
        Assert.Contains("[Production]", window.Title);
        Assert.Equal(Red, window.CurrentTab.Color);
        window.NewTabButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.All(window.Tabs.Items.Cast<EditorTab>(), t => Assert.Equal(Red, t.Color));

        // Same database, new colour: applied at once.
        await window.SaveProfileAsync(profile with { Color = "#1D4ED8" }, null);
        Assert.Equal(Blue, window.CurrentTab.Color);
        // Profile now points elsewhere: the session is still on the old database, so its label must not change.
        await window.SaveProfileAsync(profile with { Database = "other", Kind = ConnectionKind.Development }, null);
        Assert.Equal("PRODUCTION", window.KindText.Text);
        Assert.Equal(Blue, window.CurrentTab.Color);
        Ui.Screenshot(window, "production");

        Assert.True(await window.LeaveSessionAsync());
        Assert.False(window.KindBadge.IsVisible);
        Assert.Equal("dbquery", window.Title);
        Assert.All(window.Tabs.Items.Cast<EditorTab>(), t => Assert.Null(t.Color));

        await window.ConnectAsync(profile with { SavePassword = false });
        Assert.Equal(2, asked); // asked on every connection, never stored
        Assert.Empty(ui.Secrets.Saved);
        window.Close();
    });
}
