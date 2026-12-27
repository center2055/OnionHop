using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.About;
using OnionHop.App.Home;
using OnionHop.App.Logs;
using OnionHop.App.Look;
using OnionHop.App.Relays;
using OnionHop.App.Shell;
using OnionHop.App.Updates;
using OnionHop.Core;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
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
/// <param name="Outside">What Home asks of this computer and of the internet.</param>
/// <param name="Book">The log, for the page and the report.</param>
/// <param name="Detail">Makes Tor say more.</param>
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
    Outside Outside,
    LogBook Book,
    LogDetail Detail,
    TimeProvider Time,
    Action<string> Log);

/// <summary>Puts the window, the tray and the connection together, and decides what closing the window means.</summary>
internal sealed class RunningApp : IDisposable
{
    private readonly AppParts _parts;
    private readonly AppLook _look;
    private readonly SnapshotSource _source;
    private readonly StartStop _startStop;
    private readonly HomeViewModel _home;
    private readonly RelaysViewModel _relays;
    private readonly LogsViewModel _logs;
    private readonly Tray _tray;
    private readonly AsyncRelayCommand _quit;
    private StartWithComputer _autoStart;
    private Task _autoStartWritten = Task.CompletedTask;
    private CoverageMode _coverage;
    private bool _isOnlyBrowser;
    private Snapshot _told;

    public RunningApp(Application app, AppParts parts)
    {
        _parts = parts;
        var settings = Settings;
        (_autoStart, _coverage) = (settings.Get(SettingsRegistry.StartWithComputer), settings.Get(SettingsRegistry.Coverage));
        _look = new AppLook(app, settings);
        _source = new SnapshotSource(parts.Connection.Current, parts.Time, Later);
        parts.Connection.Changed += _source.Take;
        _told = parts.Connection.Current;
        parts.Connection.Changed += WriteDown;
        _startStop = new StartStop(() => _source.Current, RequestOnce, parts.Connection.ConnectAsync, parts.Connection.DisconnectAsync, _source.Take, AsksBeforeConnecting);
        _home = new HomeViewModel(_look, _source, new HomeParts(parts.Data.Settings, _startStop, parts.Connection, parts.Outside, Open, OpenReport, CopyAsync, parts.Time, Later, parts.Log));
        _home.Choices.ModeTaken += OnModeTaken;
        Updates = new UpdateWatch(new UpdateNotice(parts.Outside.Ask, parts.Outside.DataFolder, parts.Outside.Version, parts.Time, parts.Log), parts.Data.Settings, _source, Later);
        var relays = new RelayWatch(parts.Data.Relays, parts.Connection, parts.Time);
        _relays = new RelaysViewModel(_look, parts.Data.Settings, _source, relays, parts.Time, Later);
        relays.Follow(_source);
        _logs = new LogsViewModel(_look, new LogsParts(parts.Book, parts.Detail, parts.Data.Settings, Report, CopyAsync, (name, text) => parts.Outside.SaveText(Window!, name, text), parts.Time, Later));
        var model = new ShellViewModel(_look, _source, _home, Updates, parts.Outside.OpenWebsite)
        {
            Relays = _relays,
            Logs = _logs,
            About = new AboutViewModel(_look, _source, Updates, parts.Outside),
        };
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

    /// <summary>Looks for new versions.</summary>
    public UpdateWatch Updates { get; }

    private AppSettings Settings => _parts.Data.Settings.Current;

    /// <summary>Shows itself first and connects then, so that nobody waits for a window.</summary>
    /// <param name="isInTray">Nobody has asked for the window. Without a tray it is at least in the bar with the other windows.</param>
    public async Task OpenAsync(bool isInTray)
    {
        if (!isInTray) Window.Show();
        else if (!await _parts.IsTrayThere()) ShowMinimized();

        _ = LookForSystemProxyAsync();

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
        Updates.Dispose();
        _home.Dispose();
        _relays.Dispose();
        _logs.Dispose();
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

    private static void Later(Action action) => Dispatcher.UIThread.Post(action);

    private void Open(PageKind page) => Window.Model.Page = page;

    private void OpenReport()
    {
        Open(PageKind.Logs);
        _logs.OpenReport();
    }

    private string Report() => StateReport.Of(_source.Current, Asked(), Settings, _parts.Time.GetUtcNow(), _parts.Book);

    private string Asked()
    {
        try
        {
            return Diary.Of(Settle().Request);
        }
        catch (ReasonException error)
        {
            return $"The settings do not fit together: {error.Reason}";
        }
    }

    /// <summary>The connection tells one state after the other, on its own thread. The page may leave some out, the log not.</summary>
    private void WriteDown(Snapshot now)
    {
        foreach (var line in Diary.News(_told, now)) _parts.Log(line);
        _told = now;
    }

    private async Task CopyAsync(string text)
    {
        if (Window.Clipboard is not { } clipboard) return;
        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch (COMException error)
        {
            _parts.Log($"Another program holds the clipboard: {error.Message}");
        }
    }

    /// <summary>
    /// With a file that cannot be read, OnionHop does not know how the user wants to connect, and could contact Tor directly
    /// although they never want that. Then only they can say it, wherever they have pressed.
    /// </summary>
    private bool AsksBeforeConnecting()
    {
        if (_parts.Data.ClosedFiles.IsEmpty || !_home.AsksBeforeConnecting()) return false;
        Open(PageKind.Home);
        Window.BringToFront();
        return true;
    }

    private async Task LookForSystemProxyAsync()
    {
        try
        {
            _home.TellSystemProxy(await _parts.Connection.HasSystemProxyAsync());
        }
        catch (IOException error)
        {
            _parts.Log($"The proxy setting of this desktop could not be read: {error.Message}");
        }
    }

    private ConnectionRequest RequestOnce(bool onlyBrowser)
    {
        _isOnlyBrowser = onlyBrowser;
        TellNotTaken(null);
        var settled = Settle();
        _parts.Log(Diary.Of(settled.Request));
        TellUnused(settled);
        return settled.Request;
    }

    private SettledRequest Settle()
    {
        var settings = _isOnlyBrowser ? Settings.With(SettingsRegistry.Coverage, CoverageMode.Browser) : Settings;
        return RequestFrom.Settings(settings, _parts.Data.Bridges.Current, _parts.Cards);
    }

    private void TellUnused(SettledRequest settled)
    {
        foreach (var unused in settled.Unused) _parts.Log($"{unused.Setting.Key} does not count in this connection: {unused.Why}");
        _home.TellUnused(settled.Unused);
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
        ApplyToConnection(settings);
        if (_autoStart == settings.Get(SettingsRegistry.StartWithComputer)) return;
        _autoStart = settings.Get(SettingsRegistry.StartWithComputer);

        // Not on this thread: after a crash the end waits for it, and then this thread does nothing any more.
        var (before, choice) = (_autoStartWritten, _autoStart);
        _autoStartWritten = Task.Run(() => WriteAutoStartAsync(before, choice));
    });

    /// <summary>With "only my browser this time" the list marks another line. Whoever takes that one changes no setting, but means it.</summary>
    private void OnModeTaken()
    {
        var settings = Settings;
        if (!_isOnlyBrowser || _coverage != settings.Get(SettingsRegistry.Coverage)) return;
        _isOnlyBrowser = false;
        ApplyToConnection(settings);
    }

    /// <summary>A connection follows the settings while it stands. Most of them do not matter to it, and it knows which.</summary>
    private void ApplyToConnection(AppSettings settings)
    {
        // Whoever chooses now what should use Tor means it from now on.
        if (_coverage != settings.Get(SettingsRegistry.Coverage)) _isOnlyBrowser = false;
        _coverage = settings.Get(SettingsRegistry.Coverage);
        if (_source.Current.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting)) _ = ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        Reason? refusal;
        try
        {
            var settled = Settle();
            refusal = await _parts.Connection.ApplyAsync(settled.Request);
            if (refusal is null) TellUnused(settled);
        }
        catch (ReasonException error)
        {
            // The new settings do not fit together, so the connection has never heard of them.
            refusal = error.Reason;
        }

        // A newer change has taken its place, and that one is answered too.
        if (refusal?.Code == ReasonCode.Canceled) return;
        if (refusal is not null) _parts.Log($"The connection goes on without the new settings: {refusal}");
        TellNotTaken(refusal);
    }

    /// <summary>On both pages, because on both of them it can have been changed.</summary>
    private void TellNotTaken(Reason? why)
    {
        _home.TellNotTaken(why);
        _relays.TellNotTaken(why);
    }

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
