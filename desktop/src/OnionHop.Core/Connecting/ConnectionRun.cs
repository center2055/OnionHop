using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;

namespace OnionHop.Core.Connecting;

/// <summary>Why a run ended, and whether everything it changed is undone.</summary>
internal sealed record RunEnd(Reason Reason, bool Clean);

/// <summary>
/// One connection from the click until it is over and undone, with all its reconnects. It does not write the state: it tells
/// the loop of <see cref="ConnectionService"/> what to change.
/// </summary>
internal sealed class ConnectionRun
{
    /// <summary>Before each new start of Tor. The last one stays.</summary>
    private static readonly ImmutableArray<TimeSpan> Pauses =
        [TimeSpan.Zero, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)];

    /// <summary>The internet can be back at any moment, and most computers do not say so.</summary>
    private static readonly TimeSpan LongestPauseWithoutInternet = TimeSpan.FromMinutes(1);

    /// <summary>A connection that lasted so long was a good one, so the pauses begin from the start.</summary>
    private static readonly TimeSpan UntilStable = TimeSpan.FromMinutes(1);

    private readonly ConnectionParts _parts;
    private readonly RunContext _run;
    private readonly TryRunner _tries;
    private readonly NewRoutes _routes;
    private readonly UndoStack _undo;
    private ConnectionRequest _request;
    private EnginePlace? _place;
    private TunnelNeeds? _needs;

    /// <summary>Where the tries have begun. What fails after a change says nothing about the new network.</summary>
    private NetworkKey? _network;

    /// <summary>Why the last connection is over. Null: this is no reconnect, but what the user has just asked for.</summary>
    private Reason? _cause;

    /// <summary>The kind that has worked. It goes first from then on. Null: nothing has worked yet, so a failure is the end.</summary>
    private Transport? _worked;

    private int _failures;

    /// <param name="request">What the user wants.</param>
    /// <param name="parts">What comes from outside.</param>
    /// <param name="tell">Changes what is shown.</param>
    /// <param name="isBlocked">Whether the block of an earlier connection still stands.</param>
    public ConnectionRun(ConnectionRequest request, ConnectionParts parts, Action<Func<Snapshot, Snapshot>> tell, bool isBlocked)
    {
        (_request, _parts) = (request, parts);
        _run = new RunContext(parts, tell, isBlocked);
        _tries = new TryRunner(parts, _run.Engine, _run.Ways);
        _routes = new NewRoutes(_run.Engine, _run.Cover, parts.Time);
        _undo = new UndoStack(parts.Log);
    }

    /// <summary>The engine that runs now. Null: none does.</summary>
    public ITorSession? Engine => _run.Engine.Session;

    /// <summary>News from outside. The run takes it when it can.</summary>
    public void Post(RunEvent said) => _run.Post(said);

    /// <summary>Never fails. The token is the user's wish to stop and nothing else.</summary>
    public async Task<RunEnd> RunAsync(CancellationToken stop)
    {
        // Undone from the last to the first: programs are never led to a Tor that is gone.
        _undo.Push("files", ReleaseFilesAsync);
        _undo.Push("Tor", _run.Engine.StopAsync);
        _undo.Push("ports", () => _run.Cover.DisposeAsync().AsTask());
        _undo.Push("tunnel", () => _run.Cover.EndTunnelAsync(_request, byUser: stop.IsCancellationRequested));
        _undo.Push("system proxy", _run.Cover.EndSystemProxyAsync);
        _parts.Network.Facts.Changed += TellOfNetwork;
        Reason reason;
        try
        {
            reason = await ConnectAndStayAsync(stop).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            reason = stop.IsCancellationRequested ? new Reason(ReasonCode.Canceled) : Step.ReasonFor(error, ReasonCode.Internal);
        }

        _parts.Network.Facts.Changed -= TellOfNetwork;
        await _run.Rights.DisposeAsync().ConfigureAwait(false);
        _run.Tell(now => now with { State = new ConnectionState.Disconnecting() });
        return new RunEnd(reason, await _undo.RunAsync().ConfigureAwait(false));
    }

    /// <summary>Comes back when it is over for good.</summary>
    private async Task<Reason> ConnectAndStayAsync(CancellationToken stop)
    {
        if (Cover.WhyNot(_request, _parts.Tunnel) is { } missing) return missing;
        if (_parts.IsOldVersionOpen()) return new Reason(ReasonCode.OldVersionRunning);
        _place = await _parts.PrepareFiles(stop).ConfigureAwait(false);
        Link? link = null;
        var hasStood = false;
        while (true)
        {
            if (link is null)
            {
                if (await NextRoundAsync(stop).ConfigureAwait(false) is not { } end) continue;
                if (end.Link is null)
                {
                    if (_worked is null || !IsWorthAnotherRound(end.Reason!)) return end.Reason!;
                    await PauseAsync(end.Reason!, stop).ConfigureAwait(false);
                    continue;
                }

                link = end.Link;
            }

            // An engine that ends here the first time is not started again: what leads programs into Tor may be just what
            // ends it (#81). Later on it is lost like any other.
            var open = await Step.RunAsync(CoverAsync, IfCoverIsTooSlow, link.Session.Exited, stop).ConfigureAwait(false);
            if (open is not null && !(hasStood && link.Session.Exited.IsCompleted)) return open;

            // A change can have moved the HTTP port while the engine went on.
            var ports = _run.Cover.Ports;
            _run.Tell(now => now with { Ports = ports });
            hasStood = true;
            link = await StayAsync(link, stop).ConfigureAwait(false);
        }

        async Task<Reason?> CoverAsync(CancellationToken cancel) =>
            await _run.Cover.PrepareAsync(_needs!, cancel).ConfigureAwait(false) ?? await _run.Cover.CloseAsync(_needs!, cancel).ConfigureAwait(false);
    }

    private ReasonCode IfCoverIsTooSlow => _request.Coverage is Coverage.Browser ? ReasonCode.SystemProxyNotSet : ReasonCode.TunnelStartFailed;

    /// <summary>Null: something has happened after which it has to begin again.</summary>
    private async Task<RoundEnd?> NextRoundAsync(CancellationToken stop)
    {
        // A round that was broken off leaves its engine behind, and nothing of the next one may run beside it.
        await _run.Engine.StopAsync().ConfigureAwait(false);

        // The wishes can have changed since the first look.
        if (Cover.WhyNot(_request, _parts.Tunnel) is { } missing) return RoundEnd.Failed(missing);
        if (_run.Cover.NeedsPermission(_request))
        {
            _run.Tell(now => now with { State = new ConnectionState.NeedsPermission() });

            // Another network is no reason to ask again.
            if (await UnlessOvertakenAsync(AskAsync, () => false, stop).ConfigureAwait(false) is not { } asked) return null;
            if (asked.Reason is not null) return asked;
        }

        return await UnlessOvertakenAsync(ConnectAsync, () => _parts.Network.Facts.Current != _network, stop).ConfigureAwait(false);

        async Task<RoundEnd> AskAsync(CancellationToken cancel) => new(null, await _run.Cover.AskPermissionAsync(cancel).ConfigureAwait(false));
    }

    /// <summary>One round: from the network to an engine through which real data comes.</summary>
    private async Task<RoundEnd> ConnectAsync(CancellationToken cancel)
    {
        _network = _parts.Network.Facts.Current;
        _run.Ways.Begin(keepsLists: _run.Cover.KeepsTunnel(_request));

        Show(new ConnectionState.Preparing(PrepareStep.Network));
        var plan = _run.Ways.Plan(_request, _worked);
        if (plan.Problem is { } problem) return RoundEnd.Failed(problem);

        _needs = new TunnelNeeds(
            _request, _place!.Folders, _run.Ways.NamesToLookUp(_request, plan),
            plan.Attempts.Any(attempt => attempt.Way.Transport == Transport.Snowflake), _parts.Network.Facts.SearchDomains);
        var nobody = new TaskCompletionSource<Reason>().Task;
        if (await Step.RunAsync(over => _run.Cover.PrepareAsync(_needs, over), IfCoverIsTooSlow, nobody, cancel).ConfigureAwait(false) is { } open) return RoundEnd.Failed(open);
        if (plan.TestFirst) plan = await WithoutHopeAsync(await TestAsync(plan, cancel).ConfigureAwait(false), cancel).ConfigureAwait(false);

        var end = await TryAllAsync(plan, _request.Route, cancel).ConfigureAwait(false);
        var usesOtherExit = end.Reason?.Code == ReasonCode.PinnedExitUnavailable && _request.Route.ExitMayChange;
        if (usesOtherExit) end = await TryAllAsync(plan, _request.Route with { Exit = null }, cancel).ConfigureAwait(false);

        if (end.Link is not { } link) return RoundEnd.Failed(await WithoutWayOutAsync(end.Reason!, cancel).ConfigureAwait(false));
        (_worked, _run.OfflineSince) = (link.Way.Transport, null);
        _run.Ways.RememberCountry(_request.Bridges.Country);
        _run.Tell(now => now with { Notices = usesOtherExit ? now.Notices | ConnectionNotices.OtherExit : now.Notices & ~ConnectionNotices.OtherExit });
        return end;
    }

    private Task<RoundEnd> TryAllAsync(AttemptPlan plan, RouteChoice route, CancellationToken cancel)
    {
        var start = new EngineStart(_request.Expert.SocksPort, [], route, _request.UpstreamProxy, _request.Share, _request.Expert.Tor);
        return _tries.RunAsync(new Round(_parts.CreateEngine(_request.Engine, _place!.Folders), plan, start, (first, over) => LookAroundAsync(plan, first, over), ShowTries), cancel);
    }

    /// <summary>Asks the bridges and gives a better plan for that.</summary>
    private async Task<AttemptPlan> TestAsync(AttemptPlan plan, CancellationToken cancel)
    {
        Show(new ConnectionState.Preparing(PrepareStep.Bridges));
        await _run.Ways.TestAsync(_request, _worked, plan, _place!.Folders, cancel).ConfigureAwait(false);
        return _run.Ways.Plan(_request, _worked);
    }

    /// <summary>
    /// If neither a bridge nor anybody else has answered, the internet is most likely gone. A real try still decides that,
    /// because the test is too short for a slow network. But it gets less time, so that the user hears of it within a minute.
    /// </summary>
    private async Task<AttemptPlan> WithoutHopeAsync(AttemptPlan plan, CancellationToken cancel)
    {
        if (!_run.Ways.IsAllSilent || await _parts.Network.AnybodyAnswers(_request.UpstreamProxy, cancel).ConfigureAwait(false)) return plan;
        return plan with { Attempts = [.. plan.Attempts.Select((attempt, place) => place == 0 ? AttemptDeadline.Shortened(attempt) : attempt)] };
    }

    /// <summary>
    /// The first try looks blocked. The others would take minutes, and perhaps only one of them can work here or none
    /// at all. A few seconds show who answers.
    /// </summary>
    private async Task<AttemptPlan> LookAroundAsync(AttemptPlan plan, Attempt first, CancellationToken cancel)
    {
        var rest = plan with { Attempts = plan.Attempts.RemoveAt(0) };
        if (!_run.Ways.HasTested && rest.Attempts.Any(attempt => !attempt.Bridges.IsEmpty))
        {
            var better = await TestAsync(rest, cancel).ConfigureAwait(false);
            rest = better with { Attempts = better.Attempts.RemoveAll(attempt => attempt.Way == first.Way) };
        }

        // Only if a real try, the bridges and all others are silent it is certain enough. A test alone is too short for a slow
        // network, and some networks block just the addresses that are asked for this.
        if (first.Reached >= BootstrapStage.Connected || !_run.Ways.IsAllSilent) return rest;
        var reason = await WithoutWayOutAsync(first.Reason!, cancel).ConfigureAwait(false);
        return reason == first.Reason ? rest : rest with { Problem = reason };
    }

    /// <summary>If no try got anywhere, perhaps nobody does.</summary>
    private async Task<Reason> WithoutWayOutAsync(Reason reason, CancellationToken cancel)
    {
        if (_run.Ways.KnowsWayOut || ReasonTable.Of(reason.Code).EndsTries || await _parts.Network.AnybodyAnswers(_request.UpstreamProxy, cancel).ConfigureAwait(false)) return reason;
        return new Reason(LanAddressFinder.HasNetwork(_parts.Network.ReadCards()) ? ReasonCode.NothingGetsOut : ReasonCode.NoNetwork, $"{reason}");
    }

    /// <summary>Until the connection is lost or the user wants another one. Null: a new engine is needed.</summary>
    private async Task<Link?> StayAsync(Link link, CancellationToken stop)
    {
        var watcher = new Watcher(_run, _routes, _needs!, link, stop);
        WatchEnd end;
        await using (watcher.ConfigureAwait(false)) end = await watcher.StayAsync().ConfigureAwait(false);
        _request = watcher.Request;
        if (end is WatchEnd.Changed)
        {
            _failures = 0;
            _needs = _needs! with { Request = _request, SearchDomains = _parts.Network.Facts.SearchDomains };
            if (end is WatchEnd.Changed { KeepsEngine: true }) return link with { Seen = null };
        }

        // Said before the old engine ends, which can take a moment. A test of the bridges must not run beside it.
        _cause = (end as WatchEnd.Lost)?.Why;
        Show(new ConnectionState.Preparing(PrepareStep.Network));
        _run.Tell(now => now with { Route = RouteInfo.Unknown, Traffic = null });
        _run.Cover.LoseTor();
        await _run.Engine.StopAsync().ConfigureAwait(false);
        if (end is WatchEnd.Lost(var why))
        {
            if (_parts.Time.GetUtcNow() - link.Since >= UntilStable) _failures = 0;
            await PauseAsync(why, stop).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>The time until the next round. A change of the network or of the wishes ends it early.</summary>
    private async Task PauseAsync(Reason why, CancellationToken stop)
    {
        _cause = why;
        var pause = Pauses[Math.Min(_failures++, Pauses.Length - 1)];
        var isOffline = why.Code is ReasonCode.NoNetwork or ReasonCode.NothingGetsOut;
        if (isOffline && pause > LongestPauseWithoutInternet) pause = LongestPauseWithoutInternet;
        var now = _parts.Time.GetUtcNow();
        _run.OfflineSince = isOffline ? _run.OfflineSince ?? now : null;
        await UnlessOvertakenAsync(WaitAsync, () => true, stop).ConfigureAwait(false);

        async Task<object> WaitAsync(CancellationToken cancel)
        {
            var wait = Task.Delay(pause, _parts.Time, cancel);
            _run.Tell(shot => shot with
            {
                State = _run.OfflineSince is { } since
                    ? new ConnectionState.NoInternet(since)
                    : new ConnectionState.Reconnecting(why, Now: null, pause == TimeSpan.Zero ? null : now + pause),
            });
            await wait.ConfigureAwait(false);
            return why;
        }
    }

    /// <summary>
    /// What the user has to change ends a reconnect too, also a choice for which there is no bridge at all: new lists come
    /// only while a connection stands. The internet comes back by itself.
    /// </summary>
    private static bool IsWorthAnotherRound(Reason reason) =>
        reason.Code is ReasonCode.NoNetwork or ReasonCode.NothingGetsOut || (reason.Code != ReasonCode.NoBridges && !ReasonTable.Of(reason.Code).EndsTries);

    /// <summary>One step of a connection that does not stand yet. In every case it is really over afterwards.</summary>
    /// <param name="step">The step.</param>
    /// <param name="isOtherNetwork">Whether a change of the network makes the step pointless.</param>
    /// <param name="stop">The user's wish to stop.</param>
    /// <returns>Null: something has happened after which it has to begin again.</returns>
    private async Task<T?> UnlessOvertakenAsync<T>(Func<CancellationToken, Task<T>> step, Func<bool> isOtherNetwork, CancellationToken stop) where T : class
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var work = step(over.Token);
        try
        {
            while (true)
            {
                await Task.WhenAny(work, _run.Inbox.WaitToReadAsync(over.Token).AsTask()).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                if (work.IsCompleted) return await work.ConfigureAwait(false);
                if (await IsOvertakenAsync(isOtherNetwork).ConfigureAwait(false)) return null;
            }
        }
        finally
        {
            await over.CancelAsync().ConfigureAwait(false);
            await ((Task)work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<bool> IsOvertakenAsync(Func<bool> isOtherNetwork)
    {
        var isOvertaken = false;
        while (_run.Inbox.TryRead(out var said))
        {
            // Before anything has worked there is nothing that could go on meanwhile. The next round asks for the rights then.
            switch (_worked is null ? said : await _run.Rights.SiftAsync(said).ConfigureAwait(false))
            {
                case RunEvent.Change wish:
                    var change = RequestChange.Between(_request, wish.Request);
                    _request = wish.Request;
                    _run.Take(wish);
                    if (change is not { Engine: false, Exit: false, Cover: false }) (_cause, isOvertaken) = (null, true);
                    break;

                case RunEvent.NewRoute(_, var answer):
                    _run.Answer(answer, new NewRouteResult.NotConnected());
                    break;

                case RunEvent.NetworkChanged:
                    isOvertaken |= isOtherNetwork();
                    break;

                case RunEvent.TunnelLost(var why):
                    throw new ReasonException(why);
            }
        }

        if (isOvertaken) _failures = 0;
        return isOvertaken;
    }

    private void ShowTries(ImmutableArray<Attempt> attempts, int planned, bool isReady)
    {
        var now = attempts[^1];
        var ports = isReady ? _run.Cover.Ports : null;
        _run.Tell(shot => shot with { Attempts = attempts, Ports = ports ?? shot.Ports });
        if (now.Result == AttemptResult.Running) Show(isReady ? new ConnectionState.Checking(now) : new ConnectionState.Connecting(now, planned), now);
    }

    /// <summary>In a reconnect the cause stays in sight, whatever is being done.</summary>
    private void Show(ConnectionState state, Attempt? now = null)
    {
        var shown = _cause is null ? state : new ConnectionState.Reconnecting(_cause, now, NextTry: null);
        _run.Tell(shot => shot with { State = shown });
    }

    private void TellOfNetwork() => Post(new RunEvent.NetworkChanged());

    private Task ReleaseFilesAsync()
    {
        _place?.Dispose();
        return Task.CompletedTask;
    }
}
