using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Look;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>
/// The page Home. What it says comes from <see cref="HomeText"/>; this gives it the clock, the speed and what the user has
/// just done, and carries out what the buttons say.
/// </summary>
internal sealed partial class HomeViewModel : ObservableObject, IDisposable
{
    /// <summary>How long the page says that something has been done.</summary>
    public static readonly TimeSpan Moment = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly AppLook _look;
    private readonly HomeParts _parts;
    private readonly AddressLookup _lookup;
    private readonly SpeedMeter _speed = new();
    private readonly ITimer _clock;
    private readonly ITimer _moment;
    private HomeFacts _facts = new();
    private Snapshot _now;
    private CancellationTokenSource? _looking;
    private bool _hasAgreed;

    /// <summary>How the sheet is made, so that it can be made again in another language.</summary>
    private Func<Languages.Texts, HomeSheet>? _sheetOf;

    public HomeViewModel(AppLook look, SnapshotSource source, HomeParts parts)
    {
        (_look, _parts, _now) = (look, parts, source.Current);
        _lookup = new AddressLookup(parts.Outside.Web, parts.Time);
        _clock = parts.Time.CreateTimer(_ => parts.Post(OnTick), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _moment = parts.Time.CreateTimer(_ => parts.Post(() => Say(facts => facts with { News = RouteNews.None, Copied = null })), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Choices = new HomeChoices(parts.Settings, look, ExitCountries.Read());
        First = parts.Outside.First.IsNew ? new FirstStart(parts.Settings, look) : null;
        Ui = Compute();
        source.Changed += OnStateChanged;
        look.PropertyChanged += OnLookChanged;
        parts.Settings.Changed += () => parts.Post(OnSettingsChanged);
        if (parts.Outside.First.Taken is { } report) _sheetOf = texts => HomeSheet.Import(report, texts);
        Sheet = _sheetOf?.Invoke(look.Texts);
    }

    /// <summary>Everything that the page shows.</summary>
    public HomeUi Ui { get; private set => SetProperty(ref field, value); }

    public string StartText => _look.Texts[Ui.Start.Key];

    /// <summary>The switch for the system proxy, or the one for the block.</summary>
    public bool IsProtected
    {
        get => Ui.Protection.IsOn;
        set => _parts.Settings.Update(Ui.Protection.IsBlock
            ? now => now.With(SettingsRegistry.Block, value)
            : now => now.With(SettingsRegistry.ProxyScope, value ? ProxyScope.System : ProxyScope.Local));
    }

    public HomeChoices Choices { get; }

    /// <summary>The questions for a new user, at every start until somebody connects or wants to look around.</summary>
    public FirstStart? First { get; private set => Take(ref field, value); }

    /// <summary>Takes the place of the page. Null: the page is there.</summary>
    public HomeSheet? Sheet { get; private set => Take(ref field, value); }

    public bool IsFirst => Sheet is null && First is not null;

    public bool IsUsual => Sheet is null && First is null;

    private AppSettings Settings => _parts.Settings.Current;

    /// <summary>
    /// Shows the question whether to connect although the settings cannot be read. False: the user has already said yes, or
    /// there is nothing to ask.
    /// </summary>
    public bool AsksBeforeConnecting()
    {
        if (_hasAgreed) return false;
        Say(facts => facts with { AsksFirst = true });
        return true;
    }

    /// <summary>Some desktops have no setting for a proxy.</summary>
    public void TellSystemProxy(bool isThere)
    {
        First?.HasSystemProxy = isThere;
        Say(facts => facts with { HasSystemProxy = isThere });
    }

    public void Dispose()
    {
        _clock.Dispose();
        _moment.Dispose();
        _looking?.Cancel();
    }

    /// <summary>Can be pressed again while it still disconnects, so that this never locks the button of the next connection.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PressAsync() => _parts.StartStop.PressAsync(Ui.Start.Connects);

    [RelayCommand]
    private void LookAround() => EndQuestions();

    [RelayCommand]
    private void CloseSheet() => Show(null);

    [RelayCommand]
    private Task LeaveSheetAsync()
    {
        var connects = Sheet?.Connects == true;
        CloseSheet();
        return connects ? _parts.StartStop.PressAsync(connects: true) : Task.CompletedTask;
    }

    [RelayCommand]
    private void OpenPage(PageKind page)
    {
        Choices.Open = HomeList.None;
        _parts.Open(page);
    }

    /// <summary>A press on a relay opens what decides about it.</summary>
    [RelayCommand]
    private void ChooseRelay(RelayBox box)
    {
        if (box.CanChoose) Choices.Open = box.Place == 1 ? HomeList.Way : HomeList.Exit;
    }

    /// <summary>The own address is only looked up when somebody wants to see it (3.13).</summary>
    [RelayCommand]
    private Task ToggleAddressAsync()
    {
        if (!Ui.Address.CanAsk) return Task.CompletedTask;
        if (Ui.Address.Shown is not null)
        {
            Say(facts => facts with { Address = facts.Address with { IsOpen = false } });
            return Task.CompletedTask;
        }

        Say(facts => facts with { Address = facts.Address with { IsOpen = true, HasFailed = false } });
        return Ui.Address.Shown is null ? LookUpAddressAsync() : Task.CompletedTask;
    }

    [RelayCommand]
    private Task CopyAsync(string text) => _parts.Copy(text);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DoAsync(HomeButton button) => button.Action switch
    {
        HomeAction.Connect => _parts.StartStop.PressAsync(connects: true),
        HomeAction.ConnectAnyway => ConnectAnywayAsync(),
        HomeAction.OnlyMyBrowser => _parts.StartStop.PressAsync(connects: true, onlyBrowser: true),
        HomeAction.NewIdentity => TakeNewRouteAsync(),
        HomeAction.LookUpAddress => LookUpAddressAsync(),
        HomeAction.ReleaseTraffic => ReleaseTrafficAsync(),
        HomeAction.Repair => RepairAsync(),
        HomeAction.OtherWay => TakeOtherWayAsync(),
        HomeAction.AnyExit => ConnectWithAsync(now => now.With(SettingsRegistry.ExitRelay, null).With(SettingsRegistry.ExitCountry, null)),
        HomeAction.AnyFirstRelay => ConnectWithAsync(now => now.With(SettingsRegistry.EntryRelay, null).With(SettingsRegistry.EntryCountry, null)),
        HomeAction.CloseOldVersion => CloseOldVersionAsync(),
        HomeAction.CopyReport => CopyForAsync(button.Action, _parts.Outside.Report(_now)),
        HomeAction.CopyCommand => CopyForAsync(button.Action, _parts.Outside.CommandForRights),
        _ => Open(button.Action),
    };

    private Task Open(HomeAction action)
    {
        switch (action)
        {
            case HomeAction.ChooseExit: Choices.Open = HomeList.Exit; break;
            case HomeAction.OpenBridges: _parts.Open(PageKind.Bridges); break;
            case HomeAction.OpenRelays: _parts.Open(PageKind.Relays); break;
            case HomeAction.OpenApps: _parts.Open(PageKind.Apps); break;
            case HomeAction.OpenSettings: _parts.Open(PageKind.Settings); break;
            case HomeAction.OpenNetworkSettings: _parts.Outside.OpenSystemPage(Platform.SystemPage.Network); break;
            case HomeAction.OpenClockSettings: _parts.Outside.OpenSystemPage(Platform.SystemPage.Clock); break;
            case HomeAction.HelpWithScanner: Show(texts => HomeSheet.Scanner(_parts.Outside.ProgramFolder, texts)); break;
            case HomeAction.HelpWithFirewall: Show(texts => HomeSheet.Firewall(_parts.Outside.BridgeProgram, texts)); break;
            case HomeAction.HelpWithBrowser: Show(texts => HomeSheet.Browser(_now, Settings, texts)); break;
            default: throw new ArgumentOutOfRangeException(nameof(action), action, "A button that does nothing.");
        }

        return Task.CompletedTask;
    }

    private Task ConnectAnywayAsync()
    {
        _hasAgreed = true;
        Say(facts => facts with { AsksFirst = false });
        return _parts.StartStop.PressAsync(connects: true);
    }

    private async Task TakeNewRouteAsync()
    {
        var news = await _parts.Connection.TakeNewRouteAsync();
        if (news == RouteNews.Taken) ForgetAddress(staysOpen: true);
        SayForAMoment(facts => facts with { News = news });
    }

    private async Task ReleaseTrafficAsync()
    {
        if (await _parts.Connection.ReleaseTrafficAsync() is { } reason) _parts.Log($"The block could not be taken away: {reason}");
    }

    private async Task RepairAsync()
    {
        try
        {
            await _parts.Connection.CleanUpAsync();
        }
        catch (IOException error)
        {
            _parts.Log($"The network settings could not be put back: {error.Message}");
        }
    }

    /// <summary>A fixed choice that does not work is given up for the automatic one, which tries the others by itself.</summary>
    private Task TakeOtherWayAsync()
    {
        if (Settings.Get(SettingsRegistry.Bridges) == BridgeUse.Automatic)
        {
            Choices.Open = HomeList.Way;
            return Task.CompletedTask;
        }

        return ConnectWithAsync(now => now.With(SettingsRegistry.Bridges, BridgeUse.Automatic));
    }

    private Task ConnectWithAsync(Func<AppSettings, AppSettings> change)
    {
        _parts.Settings.Update(change);
        return _parts.StartStop.PressAsync(connects: true);
    }

    private async Task CloseOldVersionAsync()
    {
        await _parts.Outside.CloseOldVersion();
        await _parts.StartStop.PressAsync(connects: true);
    }

    private async Task CopyForAsync(HomeAction button, string text)
    {
        await _parts.Copy(text);
        SayForAMoment(facts => facts with { Copied = button });
    }

    private async Task LookUpAddressAsync()
    {
        // Without the port of Tor the question would go out past it, and the answer would be the wrong address.
        var isOn = _now.State is ConnectionState.Connected;
        var port = isOn ? _now.Ports?.Socks : null;
        ForgetAddress();
        using var looking = new CancellationTokenSource();
        _looking = looking;
        Say(facts => facts with { Address = new AddressFacts(IsOpen: true, IsLooking: true) });
        var found = isOn && port is null ? null : await FindAsync(port, looking.Token);
        if (_looking != looking) return;
        _looking = null;
        Say(facts => facts with { Address = new AddressFacts(IsOpen: true, HasFailed: found is null, Found: found) });
    }

    private async Task<string?> FindAsync(int? port, CancellationToken cancel)
    {
        try
        {
            return await _lookup.FindAsync(port, cancel);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Another connection or another exit, another address. What was found or is being looked up is wrong now.</summary>
    /// <param name="staysOpen">Whoever wanted to see the last one sees the next one too, as soon as the connection tells it.</param>
    private void ForgetAddress(bool staysOpen = false)
    {
        _looking?.Cancel();
        _looking = null;
        _facts = _facts with { Address = new AddressFacts(IsOpen: staysOpen && _facts.Address.IsOpen) };
    }

    private void Show(Func<Languages.Texts, HomeSheet>? sheet)
    {
        _sheetOf = sheet;
        Sheet = sheet?.Invoke(_look.Texts);
    }

    private void OnStateChanged(Snapshot now)
    {
        var before = _now;
        _now = now;
        if (StoodSince(before) != StoodSince(now) || (now.State is not ConnectionState.Off and not ConnectionState.Failed and not ConnectionState.Connected)) ForgetAddress();
        else if (ExitOf(before) != ExitOf(now)) ForgetAddress(staysOpen: true);
        if (now.State is ConnectionState.Reconnecting) _facts = _facts with { LostSince = _facts.LostSince ?? _parts.Time.GetUtcNow() };
        else _facts = _facts with { LostSince = null };

        // A failure too: it can come at once, and only the page has room for the reason.
        if (now.State is not ConnectionState.Off) EndQuestions();
        if (now.State is not (ConnectionState.Off or ConnectionState.Failed)) _facts = _facts with { AsksFirst = false };

        if (IsMoving(before) != IsMoving(now))
        {
            var pause = IsMoving(now) ? Tick : Timeout.InfiniteTimeSpan;
            _clock.Change(pause, pause);
        }

        Measure();
        Refresh();
    }

    private void EndQuestions()
    {
        if (First is null) return;
        First = null;
        _parts.Settings.Update(now => now.WithAnswered());
    }

    private void Take<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, value, name)) return;
        OnPropertyChanged(nameof(IsFirst));
        OnPropertyChanged(nameof(IsUsual));
    }

    /// <summary>The page shows a time that goes on.</summary>
    private static bool IsMoving(Snapshot now) => now.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting);

    private static DateTimeOffset? StoodSince(Snapshot now) => (now.State as ConnectionState.Connected)?.Since;

    /// <summary>Tor takes another one every few minutes, and the connection stands all the time.</summary>
    private static (ExitInfo?, RelayHop?) ExitOf(Snapshot now) => ((now.State as ConnectionState.Connected)?.Exit, now.Route.Exit);

    private void OnTick()
    {
        Measure();
        Refresh();
    }

    private void Measure()
    {
        var (down, up) = _speed.Take(_now.State is ConnectionState.Connected ? _now.Traffic : null, _parts.Time.GetUtcNow());
        _facts = _facts with { Down = down, Up = up };
    }

    private void OnSettingsChanged()
    {
        Choices.Refresh();
        Refresh();
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppLook.Texts)) return;
        Choices.Refresh();
        First?.Speak();
        Show(_sheetOf);
        Refresh();
    }

    private void SayForAMoment(Func<HomeFacts, HomeFacts> change)
    {
        Say(change);
        _moment.Change(Moment, Timeout.InfiniteTimeSpan);
    }

    private void Say(Func<HomeFacts, HomeFacts> change)
    {
        _facts = change(_facts);
        Refresh();
    }

    private void Refresh()
    {
        Choices.IsWayUsed = _now.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting);
        Ui = Compute();
        OnPropertyChanged(nameof(StartText));
        OnPropertyChanged(nameof(IsProtected));
    }

    /// <summary>
    /// What has not changed stays the same object. Otherwise every second would make new buttons, and whoever uses the
    /// keyboard would lose the one they are on.
    /// </summary>
    private HomeUi Compute()
    {
        var next = HomeText.From(_now, Settings, _look.Texts, _facts with { Now = _parts.Time.GetUtcNow() });
        if (Ui is not { } last) return next;
        return next with
        {
            Buttons = Kept(last.Buttons, next.Buttons),
            Route = next.Route with { Boxes = Kept(last.Route.Boxes, next.Route.Boxes) },
            Strip = next.Strip with { Cells = Kept(last.Strip.Cells, next.Strip.Cells) },
            Shared = Kept(last.Shared, next.Shared),
        };
    }

    private static ImmutableArray<T> Kept<T>(ImmutableArray<T> last, ImmutableArray<T> next) => last.SequenceEqual(next) ? last : next;
}
