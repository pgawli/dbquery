using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DbQuery.Editor;
using DbQuery.Firebird;

namespace DbQuery.Ui;

/// <summary>Editor tabs, execution, results and the transaction.</summary>
public partial class MainWindow
{
    private ObservableCollection<object?[]> _rows = [];
    private CancellationTokenSource? _running;
    private int _tabNumber;
    private bool _closing, _closeConfirmed;

    internal EditorTab CurrentTab => (EditorTab)Tabs.SelectedItem!;

    private void InitializeQuery()
    {
        NewTab();
        NewTabButton.Click += (_, _) => NewTab();
        OpenButton.Click += async (_, _) => await OpenFileAsync();
        SaveButton.Click += async (_, _) => await SaveFileAsync(CurrentTab);
        RunButton.Click += async (_, _) => await ExecuteAsync(false);
        ScriptButton.Click += async (_, _) => await ExecuteAsync(true);
        CancelButton.Click += async (_, _) => await CancelAsync();
        CommitButton.Click += async (_, _) => await CommitAsync();
        RollbackButton.Click += async (_, _) => await RollbackAsync();
        MoreButton.Click += async (_, _) => await LoadMoreAsync();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        Results.AddHandler(KeyDownEvent, OnCopy, RoutingStrategies.Tunnel);
        Closing += OnClosing;
    }

    private async void OnShortcut(object? sender, KeyEventArgs e)
    {
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.F9 || (control && e.Key == Key.Enter))
        {
            e.Handled = true;
            await ExecuteAsync(false);
        }
        else if (control && e.Key == Key.S)
        {
            e.Handled = true;
            await SaveFileAsync(CurrentTab);
        }
    }

    private async void OnCopy(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || !e.KeyModifiers.HasFlag(KeyModifiers.Control) || Clipboard is null) return;
        e.Handled = true;
        var selected = Results.SelectedItems.Cast<object?[]>().ToHashSet();
        await Clipboard.SetTextAsync(ResultFormat.Tsv(_rows.Where(selected.Contains))); // in grid order
    }

    private EditorTab NewTab()
    {
        var tab = new EditorTab($"Zapytanie {++_tabNumber}", () => Objects);
        tab.CloseRequested += async () => await CloseTabAsync(tab);
        tab.SetColor(_connected is null ? null : ConnectionColors.Of(_connected));
        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;
        return tab;
    }

    private async Task CloseTabAsync(EditorTab tab)
    {
        if (!await ConfirmDiscardAsync(tab)) return;
        Tabs.Items.Remove(tab);
        if (Tabs.Items.Count == 0) NewTab();
    }

    private async Task<bool> ConfirmDiscardAsync(EditorTab tab)
    {
        if (!tab.IsDirty || string.IsNullOrWhiteSpace(tab.Editor.Text) && tab.Path is null) return true;
        Tabs.SelectedItem = tab;
        return await Choose($"Zapisać zmiany w „{tab.Name_}”?", ["Zapisz", "Odrzuć", "Anuluj"]) switch
        {
            0 => await SaveFileAsync(tab),
            1 => true,
            _ => false,
        };
    }

    private static readonly FilePickerFileType[] SqlFiles =
        [new("Skrypty SQL") { Patterns = ["*.sql"] }, FilePickerFileTypes.All];

    private async Task OpenFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = SqlFiles });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        var tab = NewTab();
        try { tab.Load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tabs.Items.Remove(tab);
            await Choose(e.Message, ["OK"]);
        }
    }

    private async Task<bool> SaveFileAsync(EditorTab tab)
    {
        var path = tab.Path;
        if (path is null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new() { DefaultExtension = "sql", FileTypeChoices = SqlFiles });
            path = file?.TryGetLocalPath();
            if (path is null) return false;
        }
        try
        {
            tab.Save(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Choose("Nie zapisano pliku: " + e.Message, ["OK"]);
            return false;
        }
    }

    internal void InsertSql(string sql) => CurrentTab.Insert(sql);

    internal async Task ExecuteAsync(bool script)
    {
        if (_busy) return;
        var editor = CurrentTab.Editor;
        var sql = editor.SelectionLength > 0 ? editor.SelectedText : editor.Text;
        if (string.IsNullOrWhiteSpace(sql)) return;
        if (Session is not { } session)
        {
            Log("Brak połączenia.");
            return;
        }

        await RunQuery(async ct =>
        {
            ClearResults();
            if (script)
            {
                var result = await Task.Run(() => FbScriptRunner.RunAsync(session, sql, ct));
                Log($"Wykonano {result.Executed} z {result.Total} poleceń skryptu.");
                if (result.Error is not null) Log($"Błąd: {result.Error}\n{result.FailedStatement}");
            }
            else
            {
                var result = await Task.Run(() => session.ExecuteAsync(sql, ct));
                if (result.Columns.Count > 0) ShowRows(result);
                var what = result.Columns.Count > 0 ? $"Pobrane wiersze: {result.Rows.Count}"
                    : result.RecordsAffected >= 0 ? $"Zmienione wiersze: {result.RecordsAffected}" : "Wykonano";
                Log($"{what} ({result.Elapsed.TotalMilliseconds:0} ms)");
            }
        });
    }

    internal async Task LoadMoreAsync()
    {
        if (_busy || Session is not { } session) return;
        await RunQuery(async ct =>
        {
            foreach (var row in await Task.Run(() => session.FetchMoreAsync(ct))) _rows.Add(row);
            Log($"Pobrane wiersze: {_rows.Count}");
        });
    }

    internal Task CommitAsync() => EndTransactionAsync("Commit", s => s.CommitAsync());

    internal Task RollbackAsync() => EndTransactionAsync("Rollback", s => s.RollbackAsync());

    private async Task EndTransactionAsync(string name, Func<FbSession, Task> end)
    {
        if (_busy || Session is not { InTransaction: true } session) return;
        await RunQuery(async _ =>
        {
            await Task.Run(() => end(session));
            MoreButton.IsVisible = false; // the cursor is gone with the transaction
            Log(name + " wykonany.");
        });
    }

    /// <summary>Runs server work: SQL errors go to the message panel, a lost connection ends the session.</summary>
    private async Task RunQuery(Func<CancellationToken, Task> action)
    {
        using var cancel = new CancellationTokenSource();
        await RunBusy(async () =>
        {
            _running = cancel;
            UpdateState();
            try { await action(cancel.Token); }
            catch (Exception e) { Log("Błąd: " + e.Message); }
            finally
            {
                _running = null;
                if (Session is { HasMore: false }) MoreButton.IsVisible = false;
            }
        });
        await HandleLostConnectionAsync();
    }

    private async Task HandleLostConnectionAsync()
    {
        if (Session is not { IsBroken: true } session) return;
        await DropSessionAsync();
        await Choose("Połączenie z serwerem zostało zerwane. " + (session.CommitInDoubt
            ? "Nie wiadomo, czy zmiany zostały zatwierdzone. Sprawdź dane po ponownym połączeniu."
            : "Niezatwierdzone zmiany przepadły."), ["OK"]);
    }

    private async Task CancelAsync()
    {
        if (_running is not { } running || Session is not { CanCancel: true } session) return;
        try
        {
            running.Cancel(); // stops a script between statements
            await Task.Run(session.Cancel); // interrupts the server
        }
        catch (Exception e) { Log("Nie udało się przerwać: " + e.Message); }
    }

    private void ShowRows(ExecuteResult result)
    {
        for (var i = 0; i < result.Columns.Count; i++)
        {
            var index = i;
            Results.Columns.Add(new DataGridTemplateColumn
            {
                Header = result.Columns[i],
                MaxWidth = 500,
                CellTemplate = new FuncDataTemplate<object?[]>((row, _) =>
                {
                    var text = row is null ? "" : ResultFormat.Text(row[index]);
                    return new TextBlock
                    {
                        Text = text is null ? "NULL" : ResultFormat.OneLine(text),
                        Opacity = text is null ? 0.4 : 1,
                        Margin = new Avalonia.Thickness(8, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                }),
            });
        }
        _rows = new ObservableCollection<object?[]>(result.Rows);
        Results.ItemsSource = _rows;
        MoreButton.IsVisible = result.HasMore;
        EmptyHint.IsVisible = false;
    }

    private void ClearResults()
    {
        Results.ItemsSource = null;
        Results.Columns.Clear();
        _rows = [];
        MoreButton.IsVisible = false;
        EmptyHint.IsVisible = true;
    }

    private void OnUnhandled(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Log("Nieoczekiwany błąd: " + e.Exception.Message);
    }

    private void Log(string message)
    {
        Messages.Text = string.IsNullOrEmpty(Messages.Text)
            ? $"{DateTime.Now:HH:mm:ss}  {message}"
            : $"{Messages.Text}\n{DateTime.Now:HH:mm:ss}  {message}";
        Messages.CaretIndex = Messages.Text.Length;
    }

    private void UpdateQueryState()
    {
        var idle = !_busy && Session is not null;
        RunButton.IsEnabled = ScriptButton.IsEnabled = MoreButton.IsEnabled = idle;
        CommitButton.IsEnabled = RollbackButton.IsEnabled = idle && Session!.InTransaction;
        CancelButton.IsEnabled = _running is not null && Session is { CanCancel: true };
        TransactionBadge.IsVisible = Session is { InTransaction: true };
    }

    private async Task<bool> ConfirmLeaveAsync()
    {
        if (Session is not { IsBroken: false } session) return true;
        _busy = true;
        UpdateState();
        try
        {
            return await TransactionGuard.CanLeaveAsync(session.InTransaction,
                async () => await Choose("Transakcja jest otwarta. Co z niezatwierdzonymi zmianami?",
                        ["Commit", "Rollback", "Anuluj"]) switch
                {
                    0 => PendingChoice.Commit,
                    1 => PendingChoice.Rollback,
                    _ => PendingChoice.Cancel,
                },
                () => Task.Run(session.CommitAsync),
                () => Task.Run(session.RollbackAsync));
        }
        catch (Exception e)
        {
            Log("Błąd: " + e.Message);
            if (session.IsBroken) return false; // reported below as a lost connection
            return await Choose("Nie udało się zakończyć transakcji:\n" + e.Message,
                ["Zostań", "Rozłącz bez zatwierdzania (zmiany przepadną)"]) == 1;
        }
        finally
        {
            _busy = false;
            UpdateState();
            if (session.IsBroken) await HandleLostConnectionAsync();
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            var busy = _busy;
            if (busy && await Choose("Trwa operacja. Zamknąć mimo to? Niezatwierdzone zmiany zostaną wycofane.",
                    ["Zamknij", "Anuluj"]) != 0) return;
            foreach (var tab in Tabs.Items.Cast<EditorTab>().ToList())
                if (!await ConfirmDiscardAsync(tab)) return;
            // While busy the session is in use; the server rolls back when the process goes away.
            if (!busy && !await LeaveSessionAsync()) return;
            _closeConfirmed = true;
            Dispatcher.UIThread.Post(Close);
        }
        finally { _closing = false; }
    }
}
