using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DbQuery.Ui;

internal static class Dialogs
{
    /// <summary>Modal question. Returns the index of the clicked button, or -1 when the window was just closed.</summary>
    public static async Task<int> ChooseAsync(Window owner, string message, string[] buttons)
    {
        var dialog = Frame(420);
        var row = ButtonRow();
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i] };
            button.Click += (_, _) => dialog.Close((int?)index);
            row.Children.Add(button);
        }
        dialog.Content = Stack(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, row);
        return await dialog.ShowDialog<int?>(owner) ?? -1;
    }

    public static async Task<string?> PasswordAsync(Window owner, string message)
    {
        var dialog = Frame(360);
        var box = new TextBox { PasswordChar = '●' };
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Anuluj", IsCancel = true };
        ok.Click += (_, _) => dialog.Close(box.Text ?? "");
        cancel.Click += (_, _) => dialog.Close(null);
        var row = ButtonRow();
        row.Children.AddRange([ok, cancel]);
        dialog.Content = Stack(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, box, row);
        dialog.Opened += (_, _) => box.Focus();
        return await dialog.ShowDialog<string?>(owner);
    }

    public static Window Frame(double width) => new()
    {
        Title = "dbquery", Width = width, SizeToContent = SizeToContent.Height, CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
    };

    public static StackPanel ButtonRow() => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
    };

    public static StackPanel Stack(params Control[] children)
    {
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.AddRange(children);
        return panel;
    }
}
