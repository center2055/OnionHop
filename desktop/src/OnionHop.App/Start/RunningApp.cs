using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.Core;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Start;

/// <summary>What the app gets from outside. In a test all of it is harmless.</summary>
/// <param name="Data">What the user has chosen.</param>
/// <param name="Connection">Connects and tells the state.</param>
/// <param name="Cards">The network adapters.</param>
/// <param name="SetAutoStart">Tells the system whether to start OnionHop with the computer.</param>
/// <param name="RepairAutoStart">Points the entry of the system to this program, if the old one is gone.</param>
/// <param name="IsTrayThere">Whether a sign in the tray can be seen right now.</param>
/// <param name="EndAsync">Undoes and saves everything.</param>
/// <param name="Leave">Ends the program after that.</param>
/// <param name="Time">For pauses.</param>
/// <param name="Log">Gets what went wrong.</param>
internal sealed record AppParts(
    UserData Data,
    IConnection Connection,
    Func<IEnumerable<NetworkCard>> Cards,
    Func<StartWithComputer, Task> SetAutoStart,
    Func<StartWithComputer, Task> RepairAutoStart,
    Func<Task<bool>> IsTrayThere,
    Func<Task> EndAsync,
    Action Leave,
    TimeProvider Time,
    Action<string> Log);

/// <summary>Puts the window, the tray and the connection together, and decides what closing the window means.</summary>
internal sealed class RunningApp : IDisposable
{
    private readonly AppParts _parts;
    private readonly AppLook _look;
    private readonly SnapshotSource _source;
    private readonly StartStop _startStop;
    private readonly Tray _tray;
    private readonly AsyncRelayCommand _quit;
    private StartWithComputer _autoStart;
    private Task _autoStartWritten = Task.CompletedTask;

    public RunningApp(Application app, AppParts parts)
    {
        _parts = parts;
        var settings = Settings;
        _autoStart = settings.Get(SettingsRegistry.StartWithComputer);
        _look = new AppLook(app, settings);
        _source = new SnapshotSource(parts.Connection.Current, parts.Time, action => Dispatcher.UIThread.Post(action));
        parts.Connection.Changed += _source.Take;
        _startStop = new StartStop(() => _source.Current, Request, parts.Connection.ConnectAsync, parts.Connection.DisconnectAsync, _source.Take);
        var model = new ShellViewModel(_look, _source, _startStop);
        Window = new MainWindow(_look, model, parts.Data.WindowPlace(), WantsOwnBar(settings));
        Window.Closing += OnClosing;
        _quit = new AsyncRelayCommand(QuitAsync);
        _tray = new Tray(app, _look, model, Window.Screens.Primary?.Scaling ?? 1, new RelayCommand(Window.BringToFront), _quit);
        parts.Data.Settings.Changed += OnSettingsChanged;

        // At once and not only at the end, which a crash or a power cut never reaches.
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ShellViewModel.WantsMenuFolded)) SavePlace();
        };
    }

    public MainWindow Window { get; }

    private AppSettings Settings => _parts.Data.Settings.Current;

    /// <summary>Shows itself first and connects then, so that nobody waits for a window.</summary>
    /// <param name="isInTray">Nobody has asked for the window. Without a tray it is at least in the bar with the other windows.</param>
    public async Task OpenAsync(bool isInTray)
    {
        if (!isInTray) Window.Show();
        else if (!await _parts.IsTrayThere()) ShowMinimized();

        // It is tried again before the proxy is set.
        await TryAsync(_parts.Connection.CleanUpAsync(), "An old proxy setting could not be taken away");

        // With a file that cannot be read, OnionHop does not know how the user wants to connect. Then only they can say it.
        if (Settings.Get(SettingsRegistry.ConnectAtStart) && _parts.Data.ClosedFiles.IsEmpty) await _startStop.PressAsync(connects: true);
        await TryAsync(_parts.RepairAutoStart(_autoStart), "The start with the computer could not be repaired");
    }

    /// <summary>What a later start says. On any thread. Done when the window has heard it, which one that hangs never does.</summary>
    public Task Take(string message) => Dispatcher.UIThread.InvokeAsync(() =>
    {
        if (message == Contracts.SingleInstance.ShowMessage) Window.BringToFront();
        else if (message == Contracts.SingleInstance.ShutdownMessage) _quit.Execute(null);
    }).GetTask();

    /// <summary>The window stays and shows that it disconnects, however long that takes.</summary>
    private async Task QuitAsync()
    {
        await _parts.EndAsync();
        Dispose();
        _parts.Leave();
    }

    public void Dispose()
    {
        _tray.Dispose();
        _source.Dispose();
    }

    /// <summary>The last act, on any thread.</summary>
    public async ValueTask SaveAsync()
    {
        _parts.Data.Settings.Changed -= OnSettingsChanged;
        SavePlace();
        await _autoStartWritten;
        await _parts.Data.DisposeAsync();
    }

    private void SavePlace()
    {
        if (Window.Place is { } place) _parts.Data.Remember(place);
    }

    /// <summary>Linux always has the bar of the system, because some desktops leave a window without any buttons (#99). macOS has its own way to draw them.</summary>
    private static bool WantsOwnBar(AppSettings settings) => OperatingSystem.IsWindows() && !settings.Get(SettingsRegistry.SystemTitleBar);

    private ConnectionRequest Request()
    {
        var settled = RequestFrom.Settings(Settings, _parts.Data.Bridges.Current, _parts.Cards);
        foreach (var unused in settled.Unused) _parts.Log($"{unused.Setting.Key} does not count in this connection: {unused.Why}");
        return settled.Request;
    }

    private void ShowMinimized()
    {
        Window.WindowState = WindowState.Minimized;
        Window.Show();
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // The end of the session, or our own end. Whoever says no here keeps the computer from shutting down.
        if (e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown) return;
        e.Cancel = true;
        if (!Settings.Get(SettingsRegistry.CloseToTray)) _quit.Execute(null);
        else if (await _parts.IsTrayThere()) Window.Hide();
        else Window.WindowState = WindowState.Minimized;
    }

    private void OnSettingsChanged() => Dispatcher.UIThread.Post(() =>
    {
        var settings = Settings;
        _look.Apply(settings);
        if (Window.HasOwnBar != WantsOwnBar(settings)) Window.HasOwnBar = WantsOwnBar(settings);
        if (_autoStart == settings.Get(SettingsRegistry.StartWithComputer)) return;
        _autoStart = settings.Get(SettingsRegistry.StartWithComputer);

        // Not on this thread: after a crash the end waits for it, and then this thread does nothing any more.
        var (before, choice) = (_autoStartWritten, _autoStart);
        _autoStartWritten = Task.Run(() => WriteAutoStartAsync(before, choice));
    });

    private async Task WriteAutoStartAsync(Task before, StartWithComputer choice)
    {
        await before;
        await TryAsync(_parts.SetAutoStart(choice), "The start with the computer could not be changed");
    }

    private async Task TryAsync(Task work, string problem)
    {
        try
        {
            await work;
        }
        catch (IOException error)
        {
            _parts.Log($"{problem}: {error.Message}");
        }
    }
}
