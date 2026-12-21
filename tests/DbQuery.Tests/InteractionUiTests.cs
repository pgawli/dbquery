using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DbQuery.Tests;

/// <summary>Real key presses and button clicks, in place of clicking through by hand.</summary>
public class InteractionUiTests
{
    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(50);
        }
        Assert.True(condition());
    }

    [Fact]
    public Task F9_AndCtrlEnter_Execute_Cancel_Stops_AndDotSuggestsColumns() => Ui.Run(async () =>
    {
        await using var db = await TestDatabase.CreateAsync(3055, "UTF8", "create table klient (id integer, nazwa varchar(9))");
        await using var ui = new Ui();
        var window = ui.Window();
        window.AskPassword = _ => Task.FromResult<string?>(db.Password);
        await window.ConnectAsync(db.Profile());
        var editor = window.CurrentTab.Editor;
        Dispatcher.UIThread.RunJobs();
        editor.TextArea.Focus();

        editor.Text = "select 7 from rdb$database";
        window.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
        await WaitFor(() => window.Results.Columns.Count == 1 && window.RunButton.IsEnabled);

        window.Results.ItemsSource = null;
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        await WaitFor(() => window.Results.ItemsSource is not null && window.RunButton.IsEnabled);
        Assert.Equal("select 7 from rdb$database", editor.Text); // the shortcut did not type a newline

        editor.Text = "select count(*) from rdb$fields a, rdb$fields b, rdb$fields c, rdb$fields d";
        window.KeyPressQwerty(PhysicalKey.F9, RawInputModifiers.None);
        await WaitFor(() => window.CancelButton.IsEnabled);
        await Task.Delay(500);
        window.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await WaitFor(() => window.RunButton.IsEnabled);
        Assert.Contains("Błąd", window.Messages.Text);

        editor.Text = "select k from klient k";
        editor.CaretOffset = "select k".Length;
        editor.TextArea.Focus();
        window.KeyTextInput(".");
        Dispatcher.UIThread.RunJobs();
        Ui.Screenshot(window, "completion");
        window.KeyTextInput("na");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("select k.NAZWA from klient k", editor.Text);
    });
}
