using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using DbQuery.Connections;
using DbQuery.Firebird;

namespace DbQuery.Ui;

/// <summary>Add or edit a connection. Closes with the profile and the typed password (null = not typed).</summary>
internal sealed class ConnectionDialog : Window
{
    public sealed record Result(ConnectionProfile Profile, string? Password);

    // Every Firebird connection charset that the .NET provider accepts, the usual ones first.
    internal static readonly string[] Charsets =
    [
        "UTF8", "WIN1250", "NONE",
        "ASCII", "BIG_5", "DOS437", "DOS850", "DOS860", "DOS861", "DOS863", "DOS865", "EUCJ_0208", "GB_2312",
        "ISO8859_1", "ISO8859_2", "KOI8R", "KOI8U", "KSC_5601", "SJIS_0208", "TIS620", "UNICODE_FSS",
        "WIN1251", "WIN1252", "WIN1253", "WIN1254", "WIN1255", "WIN1256", "WIN1257",
    ];

    // Replaced by tests; the UI shows a modal prompt.
    internal Func<string, Task<string?>> AskPassword;

    public ConnectionDialog(ConnectionProfile? existing, ISecretStore secrets, bool secretsAvailable)
    {
        Title = existing is null ? "Nowe połączenie" : "Edycja połączenia";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AskPassword = message => Dialogs.PasswordAsync(this, message);

        var id = existing?.Id ?? Guid.NewGuid();
        var name = new TextBox { Text = existing?.Name };
        var host = new TextBox { Text = existing?.Host ?? "localhost" };
        var port = new NumericUpDown { Value = existing?.Port ?? 3050, Minimum = 1, Maximum = 65535, FormatString = "0" };
        var database = new TextBox { Text = existing?.Database, PlaceholderText = "ścieżka lub alias na serwerze" };
        var user = new TextBox { Text = existing?.User ?? "SYSDBA" };
        var password = new TextBox { Name = "Password", PasswordChar = '●' };
        var kind = new ComboBox
        {
            Name = "Kind",
            ItemsSource = Enum.GetValues<ConnectionKind>(),
            SelectedItem = existing?.Kind ?? ConnectionKind.Unspecified,
            ItemTemplate = new FuncDataTemplate<ConnectionKind>((k, _) => new TextBlock { Text = ConnectionColors.Label(k) }),
        };
        // A colour typed into the file by hand stays selectable, so that saving does not lose it.
        var colors = ConnectionColors.Choices.Any(c => c.Hex == existing?.Color)
            ? ConnectionColors.Choices
            : [.. ConnectionColors.Choices, new ColorChoice(existing!.Color, "Własny")];
        var color = new ComboBox
        {
            Name = "TabColor",
            ItemsSource = colors,
            SelectedItem = colors.First(c => c.Hex == existing?.Color),
            ItemTemplate = new FuncDataTemplate<ColorChoice>((c, _) => Swatch(c)),
        };
        var role = new TextBox { Text = existing?.Role };
        var charset = new ComboBox
        {
            ItemsSource = Charsets, SelectedItem = existing?.Charset ?? "UTF8",
        };
        var askEveryTime = new CheckBox
        {
            Name = "AskEveryTime",
            Content = secretsAvailable
                ? "Pytaj o hasło przy każdym połączeniu (nie zapisuj)"
                : "Pytaj o hasło przy każdym połączeniu (brak magazynu sekretów)",
            IsChecked = !secretsAvailable || existing is { SavePassword: false },
            IsEnabled = secretsAvailable,
        };
        void ShowPasswordState()
        {
            var ask = askEveryTime.IsChecked == true;
            password.IsEnabled = !ask;
            if (ask) password.Text = "";
            password.PlaceholderText = ask ? "podasz przy łączeniu"
                : existing is { SavePassword: true } ? "bez zmian" : "opcjonalne — zapytam przy łączeniu";
        }
        askEveryTime.IsCheckedChanged += (_, _) => ShowPasswordState();
        ShowPasswordState();
        var status = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };

        ConnectionProfile? Read()
        {
            if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(host.Text) ||
                string.IsNullOrWhiteSpace(database.Text) || string.IsNullOrWhiteSpace(user.Text) || port.Value is null)
            {
                status.Text = "Uzupełnij nazwę, host, port, bazę i użytkownika.";
                return null;
            }
            return new ConnectionProfile(id, name.Text.Trim(), host.Text.Trim(), (int)port.Value, database.Text.Trim(),
                user.Text.Trim(), role.Text?.Trim() ?? "", (string)charset.SelectedItem!, askEveryTime.IsChecked != true)
            {
                Kind = (ConnectionKind)kind.SelectedItem!,
                Color = ((ColorChoice)color.SelectedItem!).Hex,
            };
        }

        var test = new Button { Content = "Testuj połączenie" };
        test.Click += async (_, _) =>
        {
            if (Read() is not { } profile) return;
            var ask = !profile.SavePassword;
            if (!ask && string.IsNullOrEmpty(password.Text) && existing is not null && !profile.SameServerAs(existing))
            {
                status.Text = "Wpisz hasło — adres serwera się zmienił.";
                return;
            }
            test.IsEnabled = false;
            status.Text = "Łączenie…";
            try
            {
                var secret = ask ? null
                    : !string.IsNullOrEmpty(password.Text) ? password.Text
                    : await Task.Run(() => secrets.Get(profile.Id));
                secret ??= await AskPassword($"Hasło użytkownika {profile.User}");
                if (secret is null)
                {
                    status.Text = "";
                    return;
                }
                await Task.Run(async () =>
                {
                    await using var session = await FbSession.OpenAsync(profile, secret);
                });
                status.Text = "Połączenie działa.";
            }
            catch (Exception e) { status.Text = e.Message; }
            finally { test.IsEnabled = true; }
        };
        var ok = new Button { Content = "Zapisz", IsDefault = true };
        ok.Click += (_, _) =>
        {
            if (Read() is { } profile)
                Close(new Result(profile, string.IsNullOrEmpty(password.Text) ? null : password.Text));
        };
        var cancel = new Button { Content = "Anuluj", IsCancel = true };
        cancel.Click += (_, _) => Close(null);

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 6, ColumnSpacing = 10 };
        (string Label, Control Editor)[] rows =
        [
            ("Nazwa", name), ("Typ", kind), ("Kolor zakładek", color), ("Host", host), ("Port", port),
            ("Baza", database), ("Użytkownik", user), ("Hasło", password), ("", askEveryTime), ("Rola", role),
            ("Charset", charset),
        ];
        for (var i = 0; i < rows.Length; i++)
        {
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[i].Label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Grid.SetRow(label, i);
            Grid.SetRow(rows[i].Editor, i);
            Grid.SetColumn(rows[i].Editor, 1);
            form.Children.Add(label);
            form.Children.Add(rows[i].Editor);
        }

        var buttons = Dialogs.ButtonRow();
        buttons.Children.AddRange([test, ok, cancel]);
        Content = Dialogs.Stack(form, status, buttons);
    }

    private static Control Swatch(ColorChoice? choice)
    {
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new Border
        {
            Width = 14, Height = 14, CornerRadius = new Avalonia.CornerRadius(3),
            Background = Color.TryParse(choice?.Hex, out var color) ? new SolidColorBrush(color) : Brushes.Transparent,
        });
        row.Children.Add(new TextBlock { Text = choice?.Label });
        return row;
    }
}
