using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using DbQuery.Ui;

namespace DbQuery.Tests;

public class ConnectionDialogTests
{
    [Fact]
    public Task TestButton_ReportsSuccess_ForTypedPassword() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        var dialog = new ConnectionDialog(db.Profile() with { SavePassword = true }, new MemorySecrets(), true);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        dialog.GetLogicalDescendants().OfType<TextBox>().Single(t => t.PasswordChar == '●').Text = db.Password;
        var test = dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Testuj połączenie");
        var status = dialog.GetLogicalDescendants().OfType<SelectableTextBlock>().Single();

        test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && !test.IsEnabled; i++) await Task.Delay(50);

        Assert.Equal("Połączenie działa.", status.Text);
        Ui.Screenshot(dialog, "dialog");
        dialog.Close();
    });
}

public class CharsetListTests
{
    [Fact]
    public async Task EveryListedCharset_Connects()
    {
        await using var db = await TestDatabase.CreateAsync(3055);
        Assert.Equal(28, ConnectionDialog.Charsets.Distinct().Count());
        foreach (var charset in ConnectionDialog.Charsets)
        {
            await using var session = await db.OpenSessionAsync(charset);
            Assert.Equal("a", (await session.ExecuteAsync("select 'a' from rdb$database")).Rows[0][0]);
        }
    }
}
