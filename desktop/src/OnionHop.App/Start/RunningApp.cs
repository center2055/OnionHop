using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.About;
using OnionHop.App.Apps;
using OnionHop.App.Bridges;
using OnionHop.App.Home;
using OnionHop.App.Logs;
using OnionHop.App.Look;
using OnionHop.App.Relays;
using OnionHop.App.Settings;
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
/// <param name="FilesOf">Files that the user chooses above this window.</param>
/// <param name="ClipboardOf">What this window copies to.</param>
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
    Func<TopLevel, ITextFiles> FilesOf,
    Func<TopLevel, IClipboard?> ClipboardOf,
    LogBook Book,
    LogDetail Detail,
    TimeProvider Time,
    Action<string> Log);

/// <summary>Puts the window, the tray and the connection together, and decides what closing the window means.</summary>
internal sealed class RunningApp : IDisposable
{
    /// <summary>
    /// New rules start the tunnel anew, which every program feels. Whoever goes through the list and clicks several times gets
    /// that once.
    /// </summary>
    internal static readonly TimeSpan UntilRulesCount = TimeSpan.FromSeconds(1.5);

    private readonly AppParts _parts;
    private readonly AppLook _look;
    private readonly SnapshotSource _source;
    private readonly StartStop _startStop;
    private readonly HomeViewModel _home;
    private readonly AppsViewModel _apps;
    private readonly BridgesViewModel _bridges;
    private readonly RelaysViewModel _relays;
    private readonly SettingsViewModel _settings;
    private readonly LogsViewModel _logs;
    private readonly CopiedText _copied;
    private readonly Tray _tray;
    private readonly AsyncRelayCommand _quit;

    /// <summary>Waits for the next click, see <see cref="UntilRulesCount"/>.</summary>
    private readonly ITimer _rulesWait;

    private StartWithComputer _autoStart;
    private Task _autoStartWritten = Task.CompletedTask;
    private CoverageMode _coverage;

    /// <summary>What the connection has heard of, or will in a moment.</summary>
    private AppSettings _followed;

    private StandingWishes _wishes;
    private bool _isOnlyBrowser;
    private bool _wasOff = true;
    private RouteInfo _route = RouteInfo.Unknown;
    private Task? _end;
    private Snapshot _told;

    public RunningApp(Application app, AppParts parts)
    {
        _parts = parts;
        var settings = Settings;
        (_autoStart, _coverage, _followed) = (settings.Get(SettingsRegistry.StartWithComputer), settings.Get(SettingsRegistry.Coverage), settings);
        _rulesWait = parts.Time.CreateTimer(_ => Later(() => ApplyToConnection(Settings)), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _wishes = new StandingWishes(Wanted, []);
        _look = new AppLook(app, settings);
        _source = SnapshotSource.Of(parts.Connection, parts.Time, Later);
        _told = parts.Connection.Current;
        parts.Connection.Changed += WriteDown;
        _startStop = new StartStop(() => _source.Current, RequestOnce, parts.Connection.ConnectAsync, parts.Connection.DisconnectAsync, _source.Take, AsksBeforeConnecting);
        _copied = new CopiedText(() => Window is null ? null : parts.ClipboardOf(Window), () => Settings.Get(SettingsRegistry.ClearClipboard), parts.Time, Later, parts.Log);
        _home = new HomeViewModel(_look, _source, new HomeParts(parts.Data.Settings, parts.Data.Relays, _startStop, parts.Connection, parts.Outside, Open, OpenSetting, OpenReport, _copied.CopyAsync, parts.Time, Later, parts.Log));
        _home.Choices.ModeTaken += OnModeTaken;
        Updates = new UpdateWatch(new UpdateNotice(parts.Outside.Ask, parts.Outside.DataFolder, parts.Outside.Version, parts.Time, parts.Log), parts.Data.Settings, _source, Later);
        _bridges = new BridgesViewModel(_look, _source, new BridgesParts(parts.Outside.System, parts.Data.Settings, parts.Data.Bridges, parts.Connection, Files, () => OpenSetting(RowId.Fronts), parts.Outside.OpenSystemPage, _copied.CopyAsync, parts.Time, Later, parts.Log));
        _apps = new AppsViewModel(_look, _source, new AppsParts(parts.Outside.System, parts.Data.Settings, parts.Connection, parts.Outside.Apps, parts.Data.SiteLists, Files, Later, parts.Log));
        _apps.Choices.ModeTaken += OnModeTaken;
        var relays = new RelayWatch(parts.Data.Relays, parts.Connection, parts.Time);
        _relays = new RelaysViewModel(_look, parts.Outside.System, parts.Data.Settings, _source, relays, parts.Time, Later);
        relays.Follow(_source);
        _settings = new SettingsViewModel(_look, _source, PartsOfSettings());
        _logs = new LogsViewModel(_look, new LogsParts(parts.Book, parts.Detail, parts.Data.Settings, Report, _copied.CopyAsync, Files, parts.Time, Later, parts.Log));
        var model = new ShellViewModel(_look, _source, _home, Updates, parts.Outside.OpenWebsite)
        {
            Bridges = _bridges,
            Relays = _relays,
            Apps = _apps,
            Settings = _settings,
            Logs = _logs,
            About = new AboutViewModel(_look, _source, Updates, parts.Outside),
        };
        Window = new MainWindow(_look, model, parts.Data.WindowPlace(), WantsOwnBar(settings));
        Window.Closing += OnClosing;
        _quit = new AsyncRelayCommand(QuitAsync);
        _tray = new Tray(app, _look, model, Window.Screens.Primary?.Scaling ?? 1, new RelayCommand(Window.BringToFront), _quit);
        parts.Data.Settings.Changed += OnSettingsChanged;
        parts.Data.Bridges.Changed += OnOwnBridgesChanged;
        _source.Changed += OnStateChanged;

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

    private bool IsRunning => _source.Current.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting);

    private Wish Wanted => new(_isOnlyBrowser ? Settings.With(SettingsRegistry.Coverage, CoverageMode.Browser) : Settings, _parts.Data.Bridges.Current);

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
        await EndAsync();
        _parts.Leave();
    }

    /// <summary>Once, also if somebody quits while everything is being deleted.</summary>
    private Task EndAsync()
    {
        return _end ??= WorkAsync();

        async Task WorkAsync()
        {
            await _copied.ClearNowAsync();
            await _parts.EndAsync();
            Dispose();
        }
    }

    public void Dispose()
    {
        _rulesWait.Dispose();
        _tray.Dispose();
        Updates.Dispose();
        _home.Dispose();
        _bridges.Dispose();
        _apps.Dispose();
        _relays.Dispose();
        _logs.Dispose();
        _copied.Dispose();
        _source.Dispose();
    }

    /// <summary>The last act, on any thread.</summary>
    public async ValueTask SaveAsync()
    {
        _parts.Data.Settings.Changed -= OnSettingsChanged;
        _parts.Data.Bridges.Changed -= OnOwnBridgesChanged;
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

    private ITextFiles Files() => _parts.FilesOf(Window);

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
            return Diary.Of(Settle(Wanted).Request);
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

    private void OpenSetting(RowId row)
    {
        Open(PageKind.Settings);
        _settings.GoTo(row);
    }

    private SettingsParts PartsOfSettings()
    {
        var outside = _parts.Outside.Settings;
        return new SettingsParts(
            _parts.Data,
            new SettingsFacts(_parts.Outside.System, AppVersion.ChannelOf(_parts.Outside.Version)),
            _parts.Cards,
            outside.ImportAgain,
            Files,
            DeleteStoredAsync,
            _parts.Leave,
            isOn => _parts.Connection.SetTorOnlyAsync(isOn, CancellationToken.None),
            Open,
            OpenSites,
            _copied.CopyAsync,
            Later,
            _parts.Log);
    }

    private void OpenSites()
    {
        Open(PageKind.Apps);
        _apps.OpenSites();
    }

    /// <summary>The end of everything first: a last save would bring the files back, and Tor holds its own.</summary>
    private async Task<ImmutableArray<string>> DeleteStoredAsync()
    {
        QueueAutoStart(StartWithComputer.Off);
        await EndAsync();
        return await Task.Run(_parts.Outside.Settings.DeleteStored);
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
            var isThere = await _parts.Connection.HasSystemProxyAsync();
            _home.TellSystemProxy(isThere);
            _apps.TellSystemProxy(isThere);
            _settings.TellSystemProxy(isThere);
        }
        catch (IOException error)
        {
            _parts.Log($"The proxy setting of this desktop could not be read: {error.Message}");
        }
    }

    private ConnectionRequest RequestOnce(bool onlyBrowser)
    {
        _isOnlyBrowser = onlyBrowser;
        _wishes = new StandingWishes(Wanted, []);
        TellNotTaken(null);
        var settled = Settle(Wanted);
        _parts.Log(Diary.Of(settled.Request));
        TellUnused(settled);
        return settled.Request;
    }

    private SettledRequest Settle(Wish wish) => RequestFrom.Settings(wish.Settings, wish.Own, _parts.Cards);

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
        if (_end is not null || !Settings.Get(SettingsRegistry.CloseToTray)) _quit.Execute(null);
        else if (await _parts.IsTrayThere()) Window.Hide();
        else Window.WindowState = WindowState.Minimized;
    }

    private void OnStateChanged(Snapshot now)
    {
        // Only after a wish to disconnect. Whoever sees a failure needs what happened before it.
        var isOff = now.State is ConnectionState.Off;
        if (isOff && !_wasOff && Settings.Get(SettingsRegistry.ClearOnDisconnect)) _logs.Forget();
        _wasOff = isOff;

        if (now.Route == _route) return;
        _route = now.Route;
        if (Settings.Get(SettingsRegistry.Bridges) == BridgeUse.Own && _wishes.IsThroughGone(_parts.Data.Bridges.Current, now.Route)) ApplyToConnection(Settings);
    }

    private void OnSettingsChanged() => Dispatcher.UIThread.Post(() =>
    {
        var settings = Settings;
        _look.Apply(settings);
        if (Window.HasOwnBar != WantsOwnBar(settings)) Window.HasOwnBar = WantsOwnBar(settings);
        if (IsRunning && HasOnlyNewRules(_followed, settings))
        {
            _apps.TellChanging();
            _rulesWait.Change(UntilRulesCount, Timeout.InfiniteTimeSpan);
        }
        else
        {
            ApplyToConnection(settings);
        }

        if (_autoStart == settings.Get(SettingsRegistry.StartWithComputer)) return;
        QueueAutoStart(settings.Get(SettingsRegistry.StartWithComputer));
    });

    /// <summary>Only somebody who uses their own list can notice that it has changed. A result of a test changes nothing for the connection.</summary>
    private void OnOwnBridgesChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (Settings.Get(SettingsRegistry.Bridges) == BridgeUse.Own) ApplyToConnection(Settings);
    });

    /// <summary>Not on this thread: after a crash the end waits for it, and then this thread does nothing any more.</summary>
    private void QueueAutoStart(StartWithComputer choice)
    {
        _autoStart = choice;
        var before = _autoStartWritten;
        _autoStartWritten = Task.Run(() => WriteAutoStartAsync(before, choice));
    }

    /// <summary>
    /// The list can mark a line that the connection does not follow: with "only my browser this time", and after a no to the
    /// question for admin rights. Whoever takes that line again changes no setting, but means it.
    /// </summary>
    private void OnModeTaken()
    {
        var settings = Settings;
        if (_coverage != settings.Get(SettingsRegistry.Coverage) || !(_isOnlyBrowser || _wishes.Why is not null)) return;
        _isOnlyBrowser = false;
        _wishes = _wishes with { Refused = [] };
        ApplyToConnection(settings);
    }

    /// <summary>A connection follows the settings while it stands. Most of them do not matter to it, and it knows which.</summary>
    private void ApplyToConnection(AppSettings settings)
    {
        // Whoever chooses now what should use Tor means it from now on.
        if (_coverage != settings.Get(SettingsRegistry.Coverage)) _isOnlyBrowser = false;
        _coverage = settings.Get(SettingsRegistry.Coverage);
        _followed = settings;
        _rulesWait.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (IsRunning) _ = ApplyAsync();
    }

    private static bool HasOnlyNewRules(AppSettings before, AppSettings now)
    {
        var changed = SettingsRegistry.All.Where(setting => before.TextOf(setting) != now.TextOf(setting)).ToList();
        return changed.Count > 0 && changed.All(setting => setting == SettingsRegistry.Apps || setting == SettingsRegistry.Sites || setting == SettingsRegistry.MyCountryDirect);
    }

    /// <summary>What the connection refuses is left out, and then it is asked for the rest. So a refused mode does not keep back another exit.</summary>
    private async Task ApplyAsync()
    {
        Wish? last = null;
        while (true)
        {
            var wanted = Wanted;
            var wish = _wishes.Next(wanted, _source.Current);
            if (last is not null && (wish == last || wish == _wishes.Taken)) break;
            last = wish;

            Reason? refusal;
            try
            {
                var settled = Settle(wish);
                refusal = await _parts.Connection.ApplyAsync(settled.Request);
                if (refusal is null) TellUnused(settled);
            }
            catch (ReasonException error)
            {
                // The new settings do not fit together, so the connection has never heard of them.
                _parts.Log($"The connection goes on without the new settings: {error.Reason}");
                TellNotTaken(error.Reason);
                return;
            }

            // A newer change has taken its place, and that one is answered too.
            if (refusal?.Code == ReasonCode.Canceled) return;
            _wishes = _wishes.Answered(wanted, wish, refusal);
            if (refusal is null) break;
            _parts.Log($"The connection goes on without the new settings: {refusal}");
        }

        // The answer can be here before the news that the tunnel begins again, and the old state would look like the new rules.
        _source.Show();
        TellNotTaken(_wishes.Why);
    }

    /// <summary>On all pages on which it can have been changed.</summary>
    private void TellNotTaken(Reason? why)
    {
        _home.TellNotTaken(why);
        _apps.TellNotTaken(why);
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
