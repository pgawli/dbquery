using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using DbQuery.Connections;
using DbQuery.Ui;

namespace DbQuery.Tests;

public sealed class MemorySecrets : ISecretStore
{
    public readonly Dictionary<Guid, string> Saved = [];
    public bool IsAvailable => true;
    public void Set(Guid id, string password) => Saved[id] = password;
    public string? Get(Guid id) => Saved.GetValueOrDefault(id);
    public void Delete(Guid id) => Saved.Remove(id);
}

/// <summary>The real main window on Avalonia's headless platform, with dialogs answered by the test.</summary>
public sealed class Ui : IAsyncDisposable
{
    private static readonly HeadlessUnitTestSession Headless = HeadlessUnitTestSession.StartNew(typeof(Ui));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    private readonly string _dir = Directory.CreateTempSubdirectory("dbquery-ui-").FullName;

    private readonly List<MainWindow> _windows = [];

    public MemorySecrets Secrets { get; } = new();
    public string ProfilesFile => Path.Combine(_dir, "connections.json");

    public static Task Run(Func<Task> test) =>
        Headless.Dispatch(async () => { await test(); return true; }, TestContext.Current.CancellationToken);

    public MainWindow Window()
    {
        var window = new MainWindow(new ProfileStore(ProfilesFile), Secrets);
        window.Choose = (message, _) => throw new InvalidOperationException("Unexpected dialog: " + message);
        window.AskPassword = _ => throw new InvalidOperationException("Unexpected password prompt");
        window.Show();
        _windows.Add(window);
        return window;
    }

    /// <summary>Renders the window to a PNG for eyeballing; only when DBQUERY_SHOTS is set.</summary>
    public static void Screenshot(Avalonia.Controls.TopLevel window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("DBQUERY_SHOTS");
        if (dir is null) return;
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }

    /// <summary>Disconnects the windows, so that the test database (disposed next) can be dropped.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var window in _windows)
            if (window.Session is { } session) await session.DisposeAsync();
        Directory.Delete(_dir, true);
    }
}
