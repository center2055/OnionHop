using System.Collections.Immutable;
using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Look;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>
/// The page Home. What it says comes from <see cref="HomeText"/>; this gives it the clock, the speed and what the user has
/// just done, and carries out what the buttons say.
/// </summary>
internal sealed partial class HomeViewModel : ObservableObject, ISheetPage, IDisposable
{
    /// <summary>How long the page says that something has been done.</summary>
    public static readonly TimeSpan Moment = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly AppLook _look;
    private readonly HomeParts _parts;
    private readonly BridgeWish _bridges;
    private readonly SpeedMeter _speed = new();
    private readonly ITimer _clock;
    private readonly ITimer _moment;
    private HomeFacts _facts;
    private Snapshot _now;
    private CancellationTokenSource? _looking;
    private bool _hasAgreed;

    /// <summary>What the sheet about new bridges tells. Null: another one is there, or none.</summary>
    private BridgeNews? _news;

    /// <summary>How the sheet is made, so that it can be made again in another language.</summary>
    private Func<Languages.Texts, HomeSheet>? _sheetOf;

    public HomeViewModel(AppLook look, SnapshotSource source, HomeParts parts)
    {
        (_look, _parts, _now, _facts) = (look, parts, source.Current, new HomeFacts { System = parts.Outside.System });
        _bridges = new BridgeWish(parts.Connection, parts.Settings, ShowBridges);
        _clock = parts.Time.CreateTimer(_ => parts.Post(OnTick), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _moment = parts.Time.CreateTimer(_ => parts.Post(() => Say(facts => facts with { News = RouteNews.None, Copied = null })), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Choices = new HomeChoices(parts.Settings, look) { Relays = () => parts.Relays.Current };
        First = parts.Outside.First.IsNew ? new FirstStart(parts.Settings, look) : null;
        Ui = Compute();
        Strip = PlacesFor(Ui.Strip.Cells);
        source.Changed += OnStateChanged;
        look.PropertyChanged += OnLookChanged;
        parts.Settings.Changed += () => parts.Post(OnSettingsChanged);
        if (parts.Outside.First.Taken is { } report) _sheetOf = texts => HomeSheet.Import(report, texts);
        Sheet = _sheetOf?.Invoke(look.Texts);
    }

    /// <summary>Everything that the page shows.</summary>
    public HomeUi Ui { get; private set => SetProperty(ref field, value); }

    /// <summary>The row at the foot of the card, in places that stay.</summary>
    public ImmutableArray<StripPlace> Strip { get; private set => SetProperty(ref field, value); }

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

    /// <summary>What the next connection cannot follow.</summary>
    public void TellUnused(ImmutableArray<UnusedSetting> unused) => Say(facts => facts with { Unused = unused });

    /// <summary>What became of a changed setting while a connection stands.</summary>
    /// <param name="why">Why the connection goes on without it. Null: it has taken it, or a new one begins.</param>
    public void TellNotTaken(Reason? why) => Say(facts => facts with { NotTaken = why?.Code });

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
    private void CloseSheet()
    {
        _bridges.Stop();
        _news = null;
        Show(null);
    }

    [RelayCommand]
    private void OpenPage(PageKind page)
    {
        Choices.Open = HomeList.None;
        _parts.Open(page);
    }

    /// <summary>What Home shows of the settings stands in their second part, together with everything else about the connection.</summary>
    [RelayCommand]
    private void OpenMoreSettings()
    {
        Choices.Open = HomeList.None;
        _parts.OpenSetting(RowId.Coverage);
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
    private Task<bool> CopyAsync(string text) => _parts.Copy(text);

    /// <summary>The buttons beside the round one, and those of a sheet.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DoAsync(HomeButton button)
    {
        var news = _news;
        if (Sheet is not null) CloseSheet();
        return button.Action == HomeAction.ConnectWithNewBridges ? ConnectWithAsync(now => WithNewBridges(now, news)) : DoItAsync(button);
    }

    private Task DoItAsync(HomeButton button) => button.Action switch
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
        HomeAction.AskTor => _bridges.AskTorAsync(),
        HomeAction.LoadLists => _bridges.LoadListsAsync(),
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
            case HomeAction.ChangePort: _parts.OpenSetting(RowId.SocksPort); break;
            case HomeAction.ChangeSharing: _parts.OpenSetting(RowId.ShareInterface); break;
            case HomeAction.CheckProxy: _parts.OpenSetting(RowId.UpstreamType); break;
            case HomeAction.OpenTorOnly: _parts.OpenSetting(RowId.TorOnly); break;
            case HomeAction.CopyReport: _parts.OpenReport(); break;
            case HomeAction.OpenNetworkSettings: _parts.Outside.OpenSystemPage(Platform.SystemPage.Network); break;
            case HomeAction.OpenClockSettings: _parts.Outside.OpenSystemPage(Platform.SystemPage.Clock); break;
            case HomeAction.CloseSheet: break;
            case HomeAction.GetBridges: ShowBridges(new BridgeNews.Choice()); break;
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
        if (news == RouteNews.Taken) _parts.Log("New identity");
        SayForAMoment(facts => facts with { News = news });
    }

    private async Task ReleaseTrafficAsync()
    {
        if (await _parts.Connection.ReleaseTrafficAsync() is { } reason) _parts.Log($"The block could not be taken away: {reason}");
    }

    /// <summary>If something is still left, the state says so and the button stays.</summary>
    private async Task RepairAsync()
    {
        if (await _parts.Connection.RepairAsync() is { } reason) _parts.Log($"The network settings could not be put back: {reason}");
    }

    /// <summary>A narrow choice that does not work is given up. With the others only the user can say what else to try.</summary>
    private Task TakeOtherWayAsync()
    {
        var chosen = Settings.Get(SettingsRegistry.Bridges);
        if (chosen is BridgeUse.Automatic or BridgeUse.Always or BridgeUse.Own)
        {
            Choices.Open = HomeList.Way;
            return Task.CompletedTask;
        }

        return ConnectWithAsync(now => now.With(SettingsRegistry.Bridges, BridgeKinds.WiderThan(chosen)));
    }

    /// <summary>The sheet has said that the way changes, if the chosen one would not try them.</summary>
    private static AppSettings WithNewBridges(AppSettings now, BridgeNews? news)
    {
        var use = now.Get(SettingsRegistry.Bridges);
        return news is null || BridgeSheet.WillUse(news, use) ? now : now.With(SettingsRegistry.Bridges, BridgeKinds.WiderThan(use));
    }

    private void ShowBridges(BridgeNews? news)
    {
        if (news is null) CloseSheet();
        else Show(texts => BridgeSheet.Of(news, new HomeCase(_now, Settings, _facts), texts));
        _news = news;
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
        if (await _parts.Copy(text)) SayForAMoment(facts => facts with { Copied = button });
    }

    private async Task LookUpAddressAsync()
    {
        if (_now.State is ConnectionState.Connected)
        {
            Say(facts => facts with { Address = new AddressFacts(IsOpen: true) });
            await _parts.Connection.LookAgainAsync();
            return;
        }

        ForgetAddress();
        using var looking = new CancellationTokenSource();
        _looking = looking;
        Say(facts => facts with { Address = new AddressFacts(IsOpen: true, IsLooking: true) });
        var found = await FindOwnAddressAsync(looking.Token);
        if (_looking != looking) return;
        _looking = null;
        Say(facts => facts with { Address = new AddressFacts(IsOpen: true, HasFailed: found is null, Found: found?.ToString()) });
    }

    private async Task<IPAddress?> FindOwnAddressAsync(CancellationToken cancel)
    {
        try
        {
            return await OwnAddress.FindAsync(_parts.Outside.Ask, RequestFrom.ProxyOf(Settings), cancel);
        }
        catch (Exception error) when (error is OperationCanceledException or ReasonException)
        {
            return null;
        }
    }

    /// <summary>Another connection, another address. What was found or is being looked up is wrong now.</summary>
    private void ForgetAddress()
    {
        _looking?.Cancel();
        _looking = null;
        _facts = _facts with { Address = new AddressFacts() };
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
        if (now.State is ConnectionState.Reconnecting) _facts = _facts with { LostSince = _facts.LostSince ?? _parts.Time.GetUtcNow() };
        else _facts = _facts with { LostSince = null };
        _facts = _facts with { IsTunnelBack = now.Tunnel == TunnelCarrying.NotSure && (_facts.IsTunnelBack || before.Tunnel == TunnelCarrying.No) };

        // Whoever connects wants to see that, and no new bridges can be had meanwhile.
        if (_news is not null && now.State is not (ConnectionState.Off or ConnectionState.Failed)) CloseSheet();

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
        if (Strip.Length != Ui.Strip.Cells.Length) Strip = PlacesFor(Ui.Strip.Cells);
        foreach (var (place, cell) in Strip.Zip(Ui.Strip.Cells)) place.Cell = cell;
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
            Shared = Kept(last.Shared, next.Shared),
        };
    }

    private static ImmutableArray<StripPlace> PlacesFor(ImmutableArray<StripCell> cells) => [.. cells.Select(cell => new StripPlace(cell))];

    private static ImmutableArray<T> Kept<T>(ImmutableArray<T> last, ImmutableArray<T> next) => last.SequenceEqual(next) ? last : next;
}
