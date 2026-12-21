using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.TextMate;
using DbQuery.Editor;
using DbQuery.Firebird;
using TextMateSharp.Grammars;

namespace DbQuery.Ui;

internal sealed class EditorTab : TabItem
{
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _close = new() { Content = "×", Padding = new Avalonia.Thickness(5, 0), Background = Brushes.Transparent };
    private readonly Border _frame = new()
    {
        CornerRadius = new Avalonia.CornerRadius(5), Padding = new Avalonia.Thickness(8, 1),
        BorderThickness = new Avalonia.Thickness(1.5),
    };
    // Immutable: a static SolidColorBrush belongs to the thread that created it.
    private static readonly IBrush Neutral = Brush.Parse("#E4E7EC");
    private readonly Func<IReadOnlyList<DbObject>> _objects;
    private CompletionWindow? _completion;
    private string _name;

    public TextEditor Editor { get; } = new()
    {
        ShowLineNumbers = true,
        FontFamily = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace"),
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
    };

    public string? Path { get; private set; }
    public Encoding Encoding { get; private set; } = new UTF8Encoding(false);
    public bool IsDirty { get; private set; }
    public string Name_ => _name;
    public Color? Color { get; private set; }
    public event Action? CloseRequested;

    protected override Type StyleKeyOverride => typeof(TabItem);

    public EditorTab(string name, Func<IReadOnlyList<DbObject>> objects)
    {
        (_name, _objects) = (name, objects);

        Editor.InstallTextMate(new FirebirdRegistryOptions(ThemeName.LightPlus))
            .SetGrammar(FirebirdRegistryOptions.Scope);

        _close.Click += (_, _) => CloseRequested?.Invoke();
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        header.Children.AddRange([_title, _close]);
        _frame.Child = header;
        Header = _frame;
        FontSize = 14;
        Content = Editor;
        ShowTitle();
        Paint();

        Editor.TextChanged += (_, _) => SetDirty(true);
        Editor.TextArea.TextEntered += (_, e) =>
        {
            if (e.Text == ".") ShowCompletion();
        };
        Editor.TextArea.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            e.Handled = true;
            ShowCompletion();
        };
    }

    /// <summary>Marks the tab with the colour of the connected database; null removes it.</summary>
    public void SetColor(Color? color)
    {
        Color = color;
        Paint();
    }

    protected override void OnPropertyChanged(Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSelectedProperty) Paint();
    }

    // Only the selected tab is filled; the others keep the connection colour as an outline.
    private void Paint()
    {
        IBrush? mark = Color is { } value ? new SolidColorBrush(value) : null;
        _frame.Background = IsSelected ? mark ?? Neutral : Brushes.Transparent;
        _frame.BorderBrush = mark ?? Brushes.Transparent;
        Classes.Set("colored", mark is not null);
        if (IsSelected && mark is not null)
        {
            _title.Foreground = _close.Foreground = Brushes.White;
            return;
        }
        _title.ClearValue(TextBlock.ForegroundProperty);
        _close.ClearValue(Button.ForegroundProperty);
    }

    public void Load(string path)
    {
        var (text, encoding) = SqlFile.Read(path);
        Editor.Text = text;
        (Path, Encoding, _name) = (path, encoding, System.IO.Path.GetFileName(path));
        SetDirty(false);
    }

    public void Save(string path)
    {
        SqlFile.Write(path, Editor.Text, Encoding);
        (Path, _name) = (path, System.IO.Path.GetFileName(path));
        SetDirty(false);
    }

    /// <summary>Appends the statement and selects it, so that Run executes just that.</summary>
    public void Insert(string sql)
    {
        var separator = Editor.Document.TextLength == 0 ? "" : "\n\n";
        var start = Editor.Document.TextLength + separator.Length;
        Editor.Document.Insert(Editor.Document.TextLength, separator + sql);
        Editor.Select(start, sql.Length);
        Editor.ScrollToEnd();
    }

    private void SetDirty(bool dirty)
    {
        IsDirty = dirty;
        ShowTitle();
    }

    private void ShowTitle() => _title.Text = IsDirty ? _name + " *" : _name;

    private void ShowCompletion()
    {
        var caret = Editor.CaretOffset;
        var suggestions = SqlCompletion.Suggest(Editor.Text, caret, _objects());
        if (suggestions.Count == 0) return;

        var start = caret;
        while (start > 0 && Editor.Document.GetCharAt(start - 1) is var c && (char.IsLetterOrDigit(c) || c is '_' or '$'))
            start--;

        _completion?.Close();
        _completion = new CompletionWindow(Editor.TextArea) { StartOffset = start };
        foreach (var s in suggestions) _completion.CompletionList.CompletionData.Add(new Item(s));
        _completion.Closed += (_, _) => _completion = null;
        _completion.Show();
    }

    // Matching is done on the bare name; quoted names are inserted with their quotes.
    private sealed class Item(string insert) : ICompletionData
    {
        public IImage? Image => null;
        public string Text => insert.Trim('"');
        public object Content => insert;
        public object? Description => null;
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment segment, EventArgs e) =>
            textArea.Document.Replace(segment, insert);
    }
}
