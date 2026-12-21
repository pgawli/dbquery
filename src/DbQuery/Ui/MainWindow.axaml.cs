using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Threading;
using DbQuery.Connections;
using DbQuery.Firebird;

namespace DbQuery.Ui;

/// <summary>Connections and the object browser.</summary>
public partial class MainWindow : Window
{
    private readonly ProfileStore _store;
    private readonly ISecretStore _secrets;
    private List<ConnectionProfile> _profiles = [];
    private bool _profilesReadable = true;
    private bool _busy;
    private ConnectionProfile? _connected;

    internal FbSession? Session { get; private set; }
    internal IReadOnlyList<DbObject> Objects { get; private set; } = [];

    // Replaced by tests; the UI shows modal dialogs.
    internal Func<string, string[], Task<int>> Choose;
    internal Func<string, Task<string?>> AskPassword;

    public MainWindow() : this(new ProfileStore(ProfileStore.DefaultPath), SecretStores.ForCurrentOs()) { }

    internal MainWindow(ProfileStore store, ISecretStore secrets)
    {
        InitializeComponent();
        (_store, _secrets) = (store, secrets);
        Choose = (message, buttons) => Dialogs.ChooseAsync(this, message, buttons);
        AskPassword = message => Dialogs.PasswordAsync(this, message);
        Connections.ItemTemplate = new FuncDataTemplate<ConnectionProfile>((p, _) => ConnectionRow(p));

        ConnectButton.Click += async (_, _) => await ConnectSelectedAsync();
        Connections.DoubleTapped += async (_, _) => await ConnectSelectedAsync();
        DisconnectButton.Click += async (_, _) => await LeaveSessionAsync();
        AddButton.Click += async (_, _) => await EditProfileAsync(null);
        EditButton.Click += async (_, _) =>
        {
            if (Selected is { } p) await EditProfileAsync(p);
        };
        DeleteButton.Click += async (_, _) =>
        {
            if (Selected is { } p && await Choose($"Usunąć połączenie „{p.Name}” wraz z zapisanym hasłem?",
                    ["Usuń", "Anuluj"]) == 0)
                await DeleteProfileAsync(p);
        };
        RefreshButton.Click += async (_, _) => await RunBusy(LoadObjectsAsync);
        Connections.SelectionChanged += (_, _) => UpdateState();
        // Last resort: a bug in an event handler must not take down the process with unsaved tabs in it.
        Dispatcher.UIThread.UnhandledException += OnUnhandled;
        Closed += (_, _) => Dispatcher.UIThread.UnhandledException -= OnUnhandled;
        Opened += async (_, _) =>
        {
            if (_store.Warning is { } warning) await Choose(warning, ["OK"]);
        };

        try
        {
            _profiles = [.. _store.Load()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _profilesReadable = false; // never overwrite a file we could not read
            Opened += async (_, _) => await Choose("Nie można odczytać połączeń: " + e.Message, ["OK"]);
        }
        ShowProfiles();
        InitializeQuery();
        UpdateState();
    }

    private ConnectionProfile? Selected => Connections.SelectedItem as ConnectionProfile;

    private void ShowProfiles(Guid? select = null)
    {
        Connections.ItemsSource = _profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Connections.SelectedItem = _profiles.FirstOrDefault(p => p.Id == select);
    }

    private async Task EditProfileAsync(ConnectionProfile? existing)
    {
        var available = await Task.Run(() => _secrets.IsAvailable);
        var result = await new ConnectionDialog(existing, _secrets, available)
            .ShowDialog<ConnectionDialog.Result?>(this);
        if (result is not null) await SaveProfileAsync(result.Profile, result.Password);
    }

    internal Task SaveProfileAsync(ConnectionProfile profile, string? password) => RunBusy(async () =>
    {
        ConnectionProfile? previous = null;
        SaveProfiles(current =>
        {
            previous = current.FirstOrDefault(p => p.Id == profile.Id);
            return [.. current.Where(p => p.Id != profile.Id), profile];
        });
        ShowProfiles(profile.Id);
        var moved = previous is not null && !profile.SameServerAs(previous);
        // Restyle only while it is still the same database: an edit must never relabel a live session.
        if (_connected is { } live && live.Id == profile.Id && profile.SameServerAs(live) && profile.Database == live.Database)
            ShowConnection(profile);
        await Task.Run(() =>
        {
            if (!_secrets.IsAvailable) return;
            if (profile.SavePassword && password is not null) _secrets.Set(profile.Id, password);
            else if (!profile.SavePassword || moved) _secrets.Delete(profile.Id);
        });
    });

    internal Task DeleteProfileAsync(ConnectionProfile profile) => RunBusy(async () =>
    {
        // Secret first: if that fails the profile stays, so the secret is never orphaned.
        await Task.Run(() =>
        {
            if (_secrets.IsAvailable) _secrets.Delete(profile.Id);
        });
        SaveProfiles(current => [.. current.Where(p => p.Id != profile.Id)]);
        ShowProfiles();
    });

    // The change is applied to the file as it is now: another window may have written to it.
    private void SaveProfiles(Func<IReadOnlyList<ConnectionProfile>, List<ConnectionProfile>> change)
    {
        if (!_profilesReadable) throw new IOException("Plik z połączeniami nie został odczytany, nie zapisuję zmian.");
        var onDisk = _store.Load();
        var profiles = change(_store.Warning is null ? onDisk : _profiles);
        _store.Save(profiles);
        _profiles = profiles;
    }

    private async Task ConnectSelectedAsync()
    {
        if (!_busy && Selected is { } profile) await ConnectAsync(profile);
    }

    internal async Task ConnectAsync(ConnectionProfile profile)
    {
        if (!await LeaveSessionAsync()) return;
        await RunBusy(async () =>
        {
            var stored = await Task.Run(() =>
            {
                if (!profile.SavePassword || !_secrets.IsAvailable) return null;
                try { return _secrets.Get(profile.Id); }
                catch (Exception) { return null; } // locked keyring: fall back to asking
            });
            var password = stored ?? await AskPassword($"Hasło użytkownika {profile.User} ({profile.Name})");
            if (password is null) return;

            Session = await Task.Run(() => FbSession.OpenAsync(profile, password));
            ShowConnection(profile);
            if (stored is null && profile.SavePassword)
                await Task.Run(() =>
                {
                    if (_secrets.IsAvailable) _secrets.Set(profile.Id, password);
                });
            await LoadObjectsAsync();
            await WarnAboutCharsetAsync(profile);
        });
    }

    private async Task WarnAboutCharsetAsync(ConnectionProfile profile)
    {
        if (profile.Charset != "UTF8" || Session is not { } session) return;
        if (await Task.Run(() => session.DatabaseCharsetAsync()) == "NONE")
            Log("Uwaga: baza ma charset NONE, a połączenie UTF8. Polskie znaki zapisane przez inne programy mogą być " +
                "nieczytelne, a zapisane stąd nieczytelne dla nich. Zwykle właściwy jest charset WIN1250.");
    }

    /// <summary>Ends the current session, asking about an open transaction. False = stay connected.</summary>
    internal async Task<bool> LeaveSessionAsync()
    {
        if (Session is null) return true;
        if (_busy) return false;
        if (!await ConfirmLeaveAsync()) return false;
        await DropSessionAsync();
        return true;
    }

    private async Task DropSessionAsync()
    {
        var session = Session;
        Session = null;
        Objects = [];
        ObjectTree.Items.Clear();
        ClearResults();
        ShowConnection(null);
        UpdateState();
        if (session is not null) await Task.Run(async () => await session.DisposeAsync());
    }

    private async Task LoadObjectsAsync()
    {
        if (Session is not { } session) return;
        Objects = await Task.Run(() => session.LoadMetadataAsync());
        ObjectTree.Items.Clear();
        foreach (var (kind, title) in new[]
                 {
                     (DbObjectKind.Table, "Tabele"), (DbObjectKind.View, "Widoki"), (DbObjectKind.Procedure, "Procedury"),
                 })
        {
            var objects = Objects.Where(o => o.Kind == kind).ToList();
            var group = new TreeViewItem { Header = $"{title} ({objects.Count})", IsExpanded = kind == DbObjectKind.Table };
            foreach (var o in objects) group.Items.Add(ObjectNode(o));
            ObjectTree.Items.Add(group);
        }
    }

    private TreeViewItem ObjectNode(DbObject o)
    {
        var node = new TreeViewItem { Header = o.Name };
        if (o.Columns.Count > 0) node.Items.Add(new TreeViewItem()); // placeholder: columns are built on expand
        node.PropertyChanged += (_, e) =>
        {
            if (e.Property != TreeViewItem.IsExpandedProperty || !node.IsExpanded || node.Tag is not null) return;
            node.Tag = o;
            node.Items.Clear();
            foreach (var c in o.Columns)
                node.Items.Add(new TreeViewItem
                {
                    Header = o.Kind == DbObjectKind.Procedure
                        ? $"{(c.IsOutput ? "← " : "→ ")}{c.Name} : {c.Type}"
                        : $"{c.Name} : {c.Type}",
                });
        };
        node.ContextMenu = ScriptMenu(o);
        if (o.Kind != DbObjectKind.Procedure)
            node.DoubleTapped += (_, e) =>
            {
                e.Handled = true;
                InsertSql(FbMetadata.SelectFor(o));
            };
        return node;
    }

    private ContextMenu ScriptMenu(DbObject o)
    {
        var menu = new ContextMenu();
        var procedure = o.Kind == DbObjectKind.Procedure;
        SqlTemplate[] templates = procedure
            ? [SqlTemplate.Select, SqlTemplate.Execute]
            : [SqlTemplate.Select, SqlTemplate.Insert, SqlTemplate.Update, SqlTemplate.Delete];
        foreach (var template in templates)
        {
            var item = new MenuItem
            {
                Header = "Skrypt " + (template == SqlTemplate.Execute ? "EXECUTE PROCEDURE" : template.ToString().ToUpperInvariant()),
                // a procedure that returns nothing has nothing to select
                IsEnabled = !(procedure && template == SqlTemplate.Select && !o.Columns.Any(c => c.IsOutput)),
            };
            item.Click += (_, _) => InsertSql(FbMetadata.Script(o, template));
            menu.Items.Add(item);
        }
        return menu;
    }

    /// <summary>Title, badge and tab colour of the database the session is on; null when disconnected.</summary>
    private void ShowConnection(ConnectionProfile? profile)
    {
        _connected = profile;
        var kind = profile?.Kind ?? ConnectionKind.Unspecified;
        Title = profile is null ? "dbquery"
            : $"dbquery — {profile.Name}" + (kind == ConnectionKind.Unspecified ? "" : $" [{kind}]");
        var color = profile is null ? null : ConnectionColors.Of(profile);
        KindBadge.IsVisible = kind != ConnectionKind.Unspecified;
        KindBadge.Background = color is { } value ? new SolidColorBrush(value) : Brushes.Gray;
        KindText.Text = kind.ToString().ToUpperInvariant();
        foreach (var tab in Tabs.Items.Cast<EditorTab>()) tab.SetColor(color);
    }

    private static Control ConnectionRow(ConnectionProfile? profile)
    {
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6 };
        if (profile is null) return row;
        row.Children.Add(new Border
        {
            Width = 5, CornerRadius = new Avalonia.CornerRadius(2),
            Background = ConnectionColors.Of(profile) is { } color ? new SolidColorBrush(color) : Brushes.Transparent,
        });
        row.Children.Add(new TextBlock { Text = profile.Name });
        if (profile.Kind != ConnectionKind.Unspecified)
            row.Children.Add(new TextBlock { Text = profile.Kind.ToString(), Opacity = 0.55 });
        return row;
    }

    /// <summary>One operation at a time; errors are shown, never left unhandled.</summary>
    private async Task RunBusy(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        UpdateState();
        try { await action(); }
        catch (Exception e) { await Choose(e.Message, ["OK"]); }
        finally
        {
            _busy = false;
            UpdateState();
        }
    }

    private void UpdateState()
    {
        ConnectButton.IsEnabled = !_busy && Selected is not null;
        DisconnectButton.IsEnabled = !_busy && Session is not null;
        AddButton.IsEnabled = !_busy && _profilesReadable;
        EditButton.IsEnabled = DeleteButton.IsEnabled = !_busy && _profilesReadable && Selected is not null;
        RefreshButton.IsEnabled = !_busy && Session is not null;
        UpdateQueryState();
    }
}
