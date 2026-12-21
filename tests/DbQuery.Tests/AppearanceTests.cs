using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbQuery.Ui;

namespace DbQuery.Tests;

public class AppearanceTests
{
    [Fact]
    public Task Toolbar_RunIsAccent() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        Assert.Contains("accent", ui.Window().RunButton.Classes);
    });

    [Fact]
    public Task Toolbar_HasThreeGroups() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        Assert.Equal(3, new[] { w.NewTabButton.Parent, w.RunButton.Parent, w.CommitButton.Parent }.Distinct().Count());
        Assert.All(new[] { w.OpenButton, w.SaveButton }, b => Assert.Same(w.NewTabButton.Parent, b.Parent));
        Assert.All(new[] { w.ScriptButton, w.CancelButton }, b => Assert.Same(w.RunButton.Parent, b.Parent));
        Assert.Same(w.CommitButton.Parent, w.RollbackButton.Parent);
    });

    [Fact]
    public Task ConnectionButtons_FitOneRow() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(6, w.ConnectionButtons.Children.Count);
        Assert.Single(w.ConnectionButtons.Children.Select(c => c.Bounds.Y).Distinct());
    });

    [Fact]
    public Task IconButtons_AreNamed() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        foreach (var (button, name) in new[]
                 {
                     (w.NewTabButton, "Nowa zakładka"), (w.OpenButton, "Otwórz"), (w.SaveButton, "Zapisz (Ctrl+S)"),
                     (w.AddButton, "Dodaj"), (w.EditButton, "Edytuj"), (w.DeleteButton, "Usuń"), (w.RefreshButton, "Odśwież"),
                 })
        {
            Assert.Equal(name, ToolTip.GetTip(button));
            Assert.Equal(name, AutomationProperties.GetName(button));
        }
    });

    private static (EditorTab First, EditorTab Second) TwoTabs(MainWindow w)
    {
        var first = w.CurrentTab;
        w.NewTabButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return (first, w.CurrentTab);
    }

    private static Color? Fill(EditorTab tab) => (((Border)tab.Header!).Background as ISolidColorBrush)?.Color;

    private static Color? Outline(EditorTab tab) => (((Border)tab.Header!).BorderBrush as ISolidColorBrush)?.Color;

    [Fact]
    public Task Tabs_WithColor_OnlySelectedIsFilled() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        var (first, second) = TwoTabs(w);
        first.SetColor(Colors.Red);
        second.SetColor(Colors.Red);
        Assert.Equal((Colors.Red, Colors.Transparent, Colors.Red), (Fill(second), Fill(first), Outline(first)));

        w.Tabs.SelectedItem = first;
        Assert.Equal((Colors.Red, Colors.Transparent, Colors.Red), (Fill(first), Fill(second), Outline(second)));
    });

    [Fact]
    public Task Tabs_WithoutColor_SelectedDiffers() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        var (first, second) = TwoTabs(w);
        Assert.NotEqual(Fill(first), Fill(second));
    });

    [Fact]
    public Task Results_Empty_ShowsHint() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        Assert.True(ui.Window().EmptyHint.IsVisible);
    });

    // A coloured tab is marked by its fill; without a colour the pale fill alone is too weak.
    [Fact]
    public Task Tabs_Underline_OnlyWithoutColor() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var tab = ui.Window().CurrentTab;
        Dispatcher.UIThread.RunJobs();
        var pipe = tab.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PART_SelectedPipe");
        Assert.True(pipe.IsVisible);

        tab.SetColor(Colors.Red);
        Dispatcher.UIThread.RunJobs();
        Assert.False(pipe.IsVisible);

        tab.SetColor(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(pipe.IsVisible);
    });

    // The fill is shared by all tabs, so it must not belong to the thread that happened to create it first.
    [Fact]
    public Task Tabs_SharedFill_IsUsableFromAnyThread() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var brush = (ISolidColorBrush)((Border)ui.Window().CurrentTab.Header!).Background!;
        await Task.Run(() => brush.Color, TestContext.Current.CancellationToken);
    });

    // A toolbar that wraps when a transaction opens would push the editor down under the cursor.
    [Fact]
    public Task Toolbar_DefaultWidth_StaysInOneRow() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        w.KindBadge.IsVisible = w.TransactionBadge.IsVisible = true;
        w.KindText.Text = "DEVELOPMENT";
        Dispatcher.UIThread.RunJobs();
        var items = new Control[] { w.KindBadge, (Control)w.NewTabButton.Parent!, (Control)w.CommitButton.Parent!, w.TransactionBadge };
        Assert.Single(items.Select(c => Math.Round(c.TranslatePoint(new Point(0, c.Bounds.Height / 2), w)!.Value.Y)).Distinct());
    });

    [Fact]
    public Task Toolbar_NarrowWindow_NothingClipped() => Ui.Run(async () =>
    {
        await using var ui = new Ui();
        var w = ui.Window();
        w.Width = 800;
        w.KindBadge.IsVisible = w.TransactionBadge.IsVisible = true;
        w.KindText.Text = "DEVELOPMENT";
        Dispatcher.UIThread.RunJobs();
        foreach (var button in new[] { w.NewTabButton, w.RunButton, w.CommitButton })
        {
            var group = (Control)button.Parent!;
            var right = group.TranslatePoint(new Point(group.Bounds.Width, 0), w)!.Value.X;
            Assert.InRange(right, 1, w.ClientSize.Width);
        }
    });
}
