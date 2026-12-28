using System.Collections.Immutable;

namespace OnionHop.Core.Connecting;

/// <summary>Why the time of a connection is over.</summary>
internal abstract record WatchEnd
{
    private WatchEnd() { }

    /// <summary>The engine is gone, or nothing comes through any more.</summary>
    public sealed record Lost(Reason Why) : WatchEnd;

    /// <summary>The user wants something that needs more than a word to Tor.</summary>
    public sealed record Changed(ConnectionRequest Request, bool KeepsEngine) : WatchEnd;
}

/// <summary>
/// Everything that happens while a connection stands: the numbers, a look now and then whether it still carries, new routes
/// and other exits. Only one look runs at a time, and an old one is over before the next begins. So no late answer can
/// overwrite a newer one (#89).
/// </summary>
internal sealed class Watcher : IAsyncDisposable
{
    private static readonly TimeSpan BetweenTicks = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan BetweenLooks = TimeSpan.FromMinutes(5);

    /// <summary>While nobody is certain that the tunnel carries.</summary>
    private static readonly TimeSpan BetweenLooksAtTunnel = TimeSpan.FromMinutes(1);

    /// <summary>A program that makes Tor go back and forth between relays must not set off a look each time.</summary>
    private static readonly TimeSpan BetweenOtherExits = TimeSpan.FromSeconds(10);

    /// <summary>A change of the network comes as several in a row, and Tor needs a moment too.</summary>
    private static readonly TimeSpan UntilNetworkSettles = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long to wait when nobody answers at all. After the last one a new Tor is tried all the same: some countries block
    /// just the addresses that are asked.
    /// </summary>
    private static readonly ImmutableArray<TimeSpan> WithoutInternet = [TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)];

    /// <summary>A computer that is only busy does not hold up a tick for so long.</summary>
    private static readonly TimeSpan OnlyInStandby = TimeSpan.FromSeconds(30);

    private const int TicksBetweenProxyLooks = 5;

    private readonly RunContext _run;
    private readonly NewRoutes _routes;
    private readonly LinkCheck _check;
    private readonly Link _link;
    private readonly CancellationTokenSource _over;
    private readonly TunnelNeeds _needs;
    private ConnectionRequest _request;
    private ExitInfo? _exit;
    private RouteInfo _route = RouteInfo.Unknown;
    private Task _renewal = Task.CompletedTask;
    private Task<Look>? _look;
    private CancellationTokenSource? _stopLook;
    private DateTimeOffset _nextLook;
    private DateTimeOffset _lastTick;
    private DateTimeOffset _nextOtherExit;
    private int _looksWithoutInternet;
    private int _ticks;
    private bool _isTunnelAway;
    private bool _isOtherExit;

    /// <param name="run">What it shares with the rest of the connection.</param>
    /// <param name="routes">Has the limit for new routes, which also counts after a reconnect.</param>
    /// <param name="needs">What the user wants and the tunnel knows. It stands.</param>
    /// <param name="link">The connection.</param>
    /// <param name="stop">The user's wish to end it.</param>
    public Watcher(RunContext run, NewRoutes routes, TunnelNeeds needs, Link link, CancellationToken stop)
    {
        (_run, _routes, _needs, _request, _link) = (run, routes, needs, needs.Request, link);
        _check = new LinkCheck(run.Parts, run.Engine, run.Cover, _request.UpstreamProxy);
        _over = CancellationTokenSource.CreateLinkedTokenSource(stop);
    }

    /// <summary>What the user wants by now.</summary>
    public ConnectionRequest Request => _request;

    /// <summary>Comes back when the connection is over.</summary>
    /// <exception cref="ReasonException">The tunnel is gone for good, so programs are not led into Tor any more.</exception>
    public async Task<WatchEnd> StayAsync()
    {
        _lastTick = _run.Parts.Time.GetUtcNow();
        using var clock = new PeriodicTimer(BetweenTicks, _run.Parts.Time);
        if (_link.Session.Exited.IsCompleted) return new WatchEnd.Lost(await _link.Session.Exited.ConfigureAwait(false));

        // Tor is paused until a new plan is in place, so a look would find it dead.
        _isTunnelAway = _run.Cover.IsTunnelComingBack;

        // What has happened until now comes first. The tunnel can be gone again already.
        if (await HearAllAsync().ConfigureAwait(false) is { } early) return early;
        _renewal = Task.WhenAll(
            _run.Parts.Bridges.KeepFresh(_request.Expert.SocksPort, _run.Ways.Country, _over.Token),
            _run.Parts.Tunnel.KeepLists(_request.Expert.SocksPort, _request.Sites, _over.Token));
        ShowLink();
        if (_look is null && _nextLook == default && !_isTunnelAway) BeginLook(cancel => _check.RunAsync(_link, _request.Expert.SocksPort, _link.Seen?.Check, _link.Seen?.Route, cancel));
        var tick = clock.WaitForNextTickAsync(_over.Token).AsTask();
        var said = _run.Inbox.WaitToReadAsync(_over.Token).AsTask();
        while (true)
        {
            Task[] awaited = _look is null ? [_link.Session.Exited, tick, said] : [_link.Session.Exited, tick, said, _look];
            await Task.WhenAny(awaited).ConfigureAwait(false);
            _over.Token.ThrowIfCancellationRequested();
            if (_link.Session.Exited.IsCompleted) return new WatchEnd.Lost(await _link.Session.Exited.ConfigureAwait(false));

            // Before the look, because the news can say why that look saw nothing. They can be there before the wait for them ends.
            if (await HearAllAsync().ConfigureAwait(false) is { } end) return end;
            if (said.IsCompleted) said = _run.Inbox.WaitToReadAsync(_over.Token).AsTask();

            if (_look is { IsCompleted: true } && await TakeLookAsync().ConfigureAwait(false) is { } lost) return lost;
            if (tick.IsCompleted)
            {
                if (await TickAsync().ConfigureAwait(false) is { } other) return other;
                tick = clock.WaitForNextTickAsync(_over.Token).AsTask();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _over.CancelAsync().ConfigureAwait(false);
        await StopLookAsync().ConfigureAwait(false);
        await _renewal.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _over.Dispose();
    }

    private async Task<WatchEnd?> TickAsync()
    {
        // The computer was in standby. The network can be another one now, and the connections of Tor are dead.
        var before = _lastTick;
        _lastTick = _run.Parts.Time.GetUtcNow();
        if (_lastTick - before > OnlyInStandby) await LetNetworkSettleAsync().ConfigureAwait(false);

        if (await _link.Session.ReadTrafficAsync(_over.Token).ConfigureAwait(false) is { } traffic) _run.Tell(now => now with { Traffic = traffic });
        if (++_ticks % TicksBetweenProxyLooks == 0) await _run.Cover.LookAsync(_over.Token).ConfigureAwait(false);
        if (_look is not null || _isTunnelAway) return null;
        if (_run.Parts.Time.GetUtcNow() < _nextLook)
        {
            await FollowRouteAsync().ConfigureAwait(false);
            return null;
        }

        // Another network has other names for the devices at home. By now it has settled.
        if (!_run.Cover.FitsTunnel(_needs with { Request = _request, SearchDomains = _run.Parts.Network.Facts.SearchDomains })) return new WatchEnd.Changed(_request, KeepsEngine: true);
        BeginLook(LookAsync);
        return null;
    }

    /// <summary>
    /// Tor takes other relays every few minutes and whenever some fail. The next page that a browser opens then comes out
    /// somewhere else, and that has to be what Home says. The old address goes at once, the new one can take some seconds.
    /// </summary>
    private async Task FollowRouteAsync()
    {
        var route = await _link.Session.ReadRouteAsync(_over.Token).ConfigureAwait(false);
        if (route != _route && route.Knowledge == RouteKnowledge.Known)
        {
            if (route.Exit != _route.Exit) (_exit, _isOtherExit) = (null, true);
            _route = route;
            ShowLink();
        }

        var now = _run.Parts.Time.GetUtcNow();
        if (!_isOtherExit || now < _nextOtherExit) return;
        _nextOtherExit = now + BetweenOtherExits;
        BeginLook(LookAsync);
    }

    private Task<Look> LookAsync(CancellationToken cancel) => _check.RunAgainAsync(_link, _request.Expert.SocksPort, cancel);

    private async Task<WatchEnd?> HearAllAsync()
    {
        while (_run.Inbox.TryRead(out var news))
        {
            if (await HearAsync(news).ConfigureAwait(false) is { } end) return end;
        }

        return null;
    }

    private async Task<WatchEnd?> HearAsync(RunEvent said)
    {
        switch (await _run.Rights.SiftAsync(said).ConfigureAwait(false))
        {
            case null:
                return null;
            case RunEvent.NewRoute(var app, var answer):
                var result = await _routes.TakeAsync(app, _over.Token).ConfigureAwait(false);
                if (app is null && result is NewRouteResult.Taken) await LookForNewExitAsync().ConfigureAwait(false);
                _run.Answer(answer, result);
                return null;

            case RunEvent.LookAgain:
                _exit = null;
                ShowLink();

                // The answer of one that runs already is as new.
                if (_look is null && !_isTunnelAway) BeginLook(LookAsync);
                return null;

            case RunEvent.Change wish:
                var (problem, end) = await ChangeAsync(wish.Request).ConfigureAwait(false);
                if (problem is null) _run.Take(wish);
                else _run.Answer(wish.Answer, problem);
                return end;

            case RunEvent.NetworkChanged:
                await LetNetworkSettleAsync().ConfigureAwait(false);
                return null;

            case RunEvent.TunnelAway:
                // A paused Tor has no page to show, and that says nothing about it. It has closed all its routes, so the next page comes out elsewhere.
                _isTunnelAway = true;
                await StopLookAsync().ConfigureAwait(false);
                (_exit, _route) = (null, RouteInfo.Unknown);
                ShowLink();
                return null;

            case RunEvent.TunnelBack:
                _isTunnelAway = false;
                await StopLookAsync().ConfigureAwait(false);
                BeginLook(cancel => _check.ComeBackAsync(_link, _request.Expert.SocksPort, cancel));
                return null;

            case RunEvent.TunnelLost(var why):
                throw new ReasonException(why);

            default:
                throw new InvalidOperationException($"Nobody knows what to do with {said.GetType().Name}.");
        }
    }

    /// <summary>What runs now would only see how the old network goes away.</summary>
    private async Task LetNetworkSettleAsync()
    {
        await StopLookAsync().ConfigureAwait(false);
        _looksWithoutInternet = 0;
        _nextLook = _run.Parts.Time.GetUtcNow() + UntilNetworkSettles;
    }

    /// <summary>A wish that cannot be had leaves everything as it is.</summary>
    private async Task<(Reason? Problem, WatchEnd? End)> ChangeAsync(ConnectionRequest wanted)
    {
        var change = RequestChange.Between(_request, wanted);
        var needsNewEngine = change.Engine;
        if (change.Exit && !needsNewEngine)
        {
            var problem = await _link.Session.ChangeExitAsync(wanted.Route.Exit, _over.Token).ConfigureAwait(false);
            if (problem?.Code is ReasonCode.CountryHasNoExit or ReasonCode.PinnedExitUnavailable) return (problem, null);

            needsNewEngine = problem is not null;
            _run.Tell(now => now with { Notices = now.Notices & ~ConnectionNotices.OtherExit });
            if (!needsNewEngine) await LookForNewExitAsync().ConfigureAwait(false);
        }

        _request = wanted;
        return (null, needsNewEngine || change.Cover ? new WatchEnd.Changed(wanted, KeepsEngine: !needsNewEngine) : null);
    }

    /// <summary>The old exit is not shown any more, because it may be wrong from now on. That the next one differs is no surprise.</summary>
    private async Task LookForNewExitAsync()
    {
        await StopLookAsync().ConfigureAwait(false);
        (_exit, _route) = (null, RouteInfo.Unknown);
        ShowLink();
        if (!_isTunnelAway) BeginLook(cancel => _check.RunAsync(_link, _request.Expert.SocksPort, seen: null, RouteInfo.Unknown, cancel));
    }

    private void BeginLook(Func<CancellationToken, Task<Look>> look)
    {
        _isOtherExit = false;
        _stopLook = CancellationTokenSource.CreateLinkedTokenSource(_over.Token);
        _look = look(_stopLook.Token);
    }

    /// <summary>Done when it is really over.</summary>
    private async Task StopLookAsync()
    {
        if (_look is null) return;
        await _stopLook!.CancelAsync().ConfigureAwait(false);
        await ((Task)_look).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stopLook.Dispose();
        _look = null;
    }

    private async Task<WatchEnd?> TakeLookAsync()
    {
        var look = await _look!.ConfigureAwait(false);
        await StopLookAsync().ConfigureAwait(false);
        var now = _run.Parts.Time.GetUtcNow();
        if (look.Problem is null)
        {
            (_looksWithoutInternet, _run.OfflineSince) = (0, null);
            _nextLook = now + (_run.Cover.IsTunnelUncertain ? BetweenLooksAtTunnel : BetweenLooks);
            (_exit, _route) = (look.Exit, look.Route);
            if (look.IsExitUncertain) (_isOtherExit, _nextOtherExit) = (true, now + BetweenOtherExits);
            ShowLink();
            return null;
        }

        if (look.IsOnline) return new WatchEnd.Lost(look.Problem);
        if (_looksWithoutInternet == WithoutInternet.Length) return new WatchEnd.Lost(new Reason(ReasonCode.NothingGetsOut, $"{look.Problem}"));
        _nextLook = now + WithoutInternet[_looksWithoutInternet++];
        _run.OfflineSince ??= now;
        ShowLink();
        return null;
    }

    private void ShowLink()
    {
        ConnectionState state = _run.OfflineSince is { } since ? new ConnectionState.NoInternet(since) : new ConnectionState.Connected(_link.Since, _link.Way, _exit);
        var route = _route;
        _run.Tell(now => now with { State = state, Route = route });
    }
}
