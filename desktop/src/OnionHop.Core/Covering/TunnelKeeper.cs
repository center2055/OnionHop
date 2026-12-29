using System.Text.RegularExpressions;
using System.Threading.Channels;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>
/// The tunnel of one connection. It starts and ends it, and hears what the helper says by itself. When the tunnel program
/// ends, Tor is paused at once and goes on when the program is back: a Tor that is left alone meanwhile loses all its
/// connections, blames its relays and can need minutes.
/// </summary>
internal sealed partial class TunnelKeeper : IAsyncDisposable
{
    private readonly TunnelParts _parts;
    private readonly EngineSlot _engine;
    private readonly Action<Func<Snapshot, Snapshot>> _tell;
    private readonly Action<RunEvent> _post;
    private readonly Action<string> _log;

    /// <summary>What the helper has said, and between it what was done here. So nobody takes the end of an old tunnel for that of a new one.</summary>
    private readonly Channel<Func<Task>> _inOrder = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });

    private readonly Task _hearing;
    private volatile Standing? _standing;
    private volatile bool _isTorReady;
    private volatile bool _hasPermission;
    private volatile bool _isComingBack;
    private volatile bool _isUncertain;
    private volatile bool _hasFoundBlock;

    /// <summary>
    /// Whether the helper has said that the tunnel runs. Only then its end is news. Like the next two it changes only when it
    /// is its turn.
    /// </summary>
    private bool _isUp;

    /// <summary>Another one each time the program ends. Done when it runs again or is lost for good.</summary>
    private volatile TaskCompletionSource _isBack = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Why a tunnel that nobody has ended is gone.</summary>
    private Reason? _whyLost;

    /// <param name="Plan">What the helper was told.</param>
    /// <param name="Request">What the plan was made from.</param>
    /// <param name="IsUp">False: the start has failed or was broken off, or still goes on.</param>
    /// <param name="HasStood">Whether it or one before it in this connection has ever stood.</param>
    private sealed record Standing(RoutingPlan Plan, ConnectionRequest Request, bool IsUp, bool HasStood);

    /// <param name="parts">The helper and what goes with it.</param>
    /// <param name="engine">Is paused while the tunnel program is away.</param>
    /// <param name="tell">Changes what is shown.</param>
    /// <param name="post">Gets the news that the tunnel is back, or lost for good.</param>
    /// <param name="log">Gets lines that are not cleaned yet.</param>
    public TunnelKeeper(TunnelParts parts, EngineSlot engine, Action<Func<Snapshot, Snapshot>> tell, Action<RunEvent> post, Action<string> log)
    {
        (_parts, _engine, _tell, _post, _log) = (parts, engine, tell, post, log);
        _isBack.SetResult();
        _hearing = HearAsync();
        _parts.Host.Happened += Hear;
        _parts.Host.Lost += Lose;
    }

    public RoutingPlan? Plan => _standing?.Plan;

    /// <summary>Whether there is a helper with rights. Without one the user has to be asked.</summary>
    public bool HasPermission => _hasPermission;

    /// <summary>Whether the helper has found a block when it started, that of an earlier one.</summary>
    public bool HasFoundBlock => _hasFoundBlock;

    /// <summary>
    /// Whether it stands and stays as it is, also in this network. An ending too many does no harm: only the user's own and
    /// those of common routers are ever taken. So a network that is away for a moment is no reason for a new plan.
    /// </summary>
    public bool Fits(TunnelNeeds needs) => Fits(needs.Request) && !needs.EndingsAtHome.Except(_standing!.Plan.Names.HomeSuffixes).Any();

    /// <summary>Whether it stands and stays as it is for this request.</summary>
    public bool Fits(ConnectionRequest request) => _standing is { IsUp: true } standing && !RequestChange.Between(standing.Request, request).Tunnel;

    /// <summary>Whether it stands and has to begin again for this request.</summary>
    public bool HasOldPlanFor(ConnectionRequest request) => _standing is { IsUp: true } && !Fits(request);

    /// <summary>
    /// It has just got a new plan while Tor was there. Tor was paused meanwhile and needs a moment, so the news that the
    /// tunnel is back leads to the check, with all the patience that Tor needs then.
    /// </summary>
    public bool IsComingBack => _isComingBack;

    /// <summary>
    /// The last look saw no page, but the request arrived in Tor. A site that is down looks the same. Or the program has just
    /// come back, and the look at it was broken off, by a change of the network or a standby.
    /// </summary>
    public bool IsUncertain => _isUncertain;

    /// <summary>Asks the user. Not if the tunnel has just been lost: that ends the connection, and the question would be for nothing.</summary>
    public async Task<Reason?> AskPermissionAsync(CancellationToken cancel)
    {
        if (await WhyLostAsync(cancel).ConfigureAwait(false) is { } lost) return lost;
        var refusal = await _parts.Host.AskPermissionAsync(cancel).ConfigureAwait(false);

        // What it has found counts from here on.
        await InTurnAsync(() => { }).WaitAsync(cancel).ConfigureAwait(false);
        _hasPermission = refusal is null;
        return refusal;
    }

    /// <summary>Starts the tunnel, or gives it a new plan if the user has changed something. A tunnel that fits is not touched.</summary>
    /// <returns>Null: it stands, and with the block nothing gets past it.</returns>
    public async Task<Reason?> StartAsync(TunnelNeeds needs, CancellationToken cancel)
    {
        var (request, before) = (needs.Request, _standing);
        if (Fits(needs)) return null;

        // Noted before the change, because a tunnel that only half stands has to be undone as well.
        var plan = _parts.Plan(needs);
        await BeforeOwnChangeAsync().ConfigureAwait(false);
        var standing = _standing = new Standing(plan, request, IsUp: false, HasStood: before is { HasStood: true });
        _isComingBack = before is { IsUp: true } && _isTorReady;
        if (before is { IsUp: true })
        {
            // In one step, or a look that is just ending would call the old tunnel fine once more.
            await InTurnAsync(() =>
            {
                if (_isComingBack) NoteThatItIsAway();
                _tell(now => now with { Tunnel = TunnelCarrying.No });
            }).ConfigureAwait(false);
        }

        if (_isComingBack)
        {
            // The helper starts its program again for this, which is the same for Tor as an end of that program. What it
            // says next, that the tunnel runs, lets Tor go on.
            await _engine.PauseAsync().ConfigureAwait(false);
            _isTorReady = false;
        }

        // The helper adds those that cannot be read before it says that the tunnel stands.
        _tell(now => now with { ListsLeftOut = [.. plan.Sites.Where(site => site.Lists.IsEmpty).Select(site => SiteList.NameFor(site.Kind, site.Value)).OfType<string>()] });
        if (await _parts.Host.StartAsync(plan, request.Block, cancel).ConfigureAwait(false) is { } problem) return problem;
        if (before is { Request.Block: true } && !request.Block && await ReleaseAsync().ConfigureAwait(false) is { } closed) return closed;

        _standing = standing with { IsUp = true, HasStood = true };
        var isNews = request.Block ? ConnectionNotices.None : WhatGotOut(before);

        // It runs again, and nobody has seen yet that it carries.
        _tell(now => now.WithBlock(request.Block ? BlockState.On : BlockState.Off, request.Coverage is Coverage.SomeApps) with
        {
            Tunnel = now.Tunnel == TunnelCarrying.No ? TunnelCarrying.NotSure : now.Tunnel,
        });
        if (isNews != ConnectionNotices.None) Notice(isNews);

        // A helper that has just started its program knows of no Tor.
        if (_isTorReady) await SendTorReadyAsync().WaitAsync(cancel).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// Between two plans, and after a start that was broken off, programs are outside. Before the first one all of them were.
    /// </summary>
    private static ConnectionNotices WhatGotOut(Standing? before) => before switch
    {
        not { HasStood: true } => ConnectionNotices.OldConnections,
        { Request.Block: true } => ConnectionNotices.None,
        _ => ConnectionNotices.WereOutside,
    };

    /// <summary>The block of an earlier connection, which has failed. Nothing could reach Tor through it.</summary>
    public async Task<Reason?> ReleaseAsync()
    {
        if (await _parts.Host.ReleaseBlockAsync().ConfigureAwait(false) is { } problem) return problem;
        _tell(now => now.WithBlock(BlockState.Off, onlyApps: false));
        return null;
    }

    /// <summary>Tor can answer now. The tunnel asks it for addresses only then.</summary>
    public async Task TellTorReadyAsync(CancellationToken cancel)
    {
        if (_isTorReady) return;
        _isTorReady = true;
        if (_standing is not null) await SendTorReadyAsync().WaitAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Tor cannot answer any more. Nobody waits for the helper here: while it starts its program again it answers nothing for
    /// up to a minute, and only the word to stop, which would then have to wait as well, ends that.
    /// </summary>
    public void TellTorGone()
    {
        _isComingBack = false;
        if (!_isTorReady) return;
        _isTorReady = false;
        if (_standing is not null) _ = SendTorReadyAsync();
    }

    /// <summary>Whether requests really go through it. One that does not carry is worse than none, because it looks like one (#83).</summary>
    public async Task<Reason?> CheckAsync(CancellationToken cancel)
    {
        _isComingBack = false;
        if (_standing is not { } standing)
        {
            _isUncertain = false;
            return null;
        }

        while (true)
        {
            var isThere = _isBack;
            await isThere.Task.WaitAsync(cancel).ConfigureAwait(false);
            if (await WhyLostAsync(cancel).ConfigureAwait(false) is { } gone) return gone;
            var carrying = await _parts.Check(standing.Plan, _engine.Session, cancel).ConfigureAwait(false);

            // It can end while it is looked at, and then nobody may be called connected first. If only its program has ended,
            // the helper brings it back, and what was seen says nothing: no page came because of that, or one came before.
            var (lost, isOver) = (default(Reason?), false);
            await InTurnAsync(() =>
            {
                (lost, isOver) = (_whyLost, isThere == _isBack);
                if (lost is null && isOver) _tell(now => now with { Tunnel = carrying });
            }).WaitAsync(cancel).ConfigureAwait(false);
            if (lost is not null) return lost;
            if (!isOver) continue;
            _isUncertain = carrying == TunnelCarrying.NotSure;
            return carrying == TunnelCarrying.No ? new Reason(ReasonCode.TunnelNotCarrying) : null;
        }
    }

    /// <summary>Takes the tunnel away. Does nothing if there is none.</summary>
    /// <param name="keepBlock">After a failure: nothing gets out until the user says so. Only if there was a block.</param>
    /// <exception cref="ReasonException">Something of it is still there.</exception>
    public async Task EndAsync(bool keepBlock)
    {
        if (_standing is null) return;
        await BeforeOwnChangeAsync().ConfigureAwait(false);
        var keeps = keepBlock && _standing.Request.Block;
        _standing = null;
        if (await _parts.Host.StopAsync(keeps).ConfigureAwait(false) is { } problem)
        {
            TellLeftovers();
            throw new ReasonException(problem);
        }

        _tell(now => (keeps ? now : now.WithBlock(BlockState.Off, onlyApps: false)) with { Tunnel = TunnelCarrying.NotApplicable, ListsLeftOut = [] });
    }

    public async ValueTask DisposeAsync()
    {
        _parts.Host.Happened -= Hear;
        _parts.Host.Lost -= Lose;
        _inOrder.Writer.TryComplete();
        await _hearing.ConfigureAwait(false);
    }

    private void Hear(HelperEvent said) => _inOrder.Writer.TryWrite(() => TakeAsync(said));

    /// <summary>The helper itself has ended, and the tunnel with it. The next one needs the rights again.</summary>
    private void Lose(Reason why)
    {
        _ = InTurnAsync(() => GiveUp(why));

        // Only then, so that whoever sees it and wants to ask the user finds out why it is gone.
        _hasPermission = false;
    }

    /// <summary>Only a helper can put back the rest, the next one at its start.</summary>
    private void TellLeftovers() => _tell(now => now with { RepairNeeded = true, CleanUpNeeded = true });

    /// <summary>Everything the helper has said until now counts.</summary>
    private async Task<Reason?> WhyLostAsync(CancellationToken cancel)
    {
        Reason? lost = null;
        await InTurnAsync(() => lost = _whyLost).WaitAsync(cancel).ConfigureAwait(false);
        return lost;
    }

    private void NoteThatItIsAway() => _isBack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What the tunnel does from now on was wanted.</summary>
    private Task BeforeOwnChangeAsync() => InTurnAsync(() => (_isUp, _whyLost) = (false, null));

    /// <summary>Done when everything that was said before has been heard.</summary>
    private Task InTurnAsync(Action change)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _inOrder.Writer.TryWrite(() =>
        {
            change();
            done.SetResult();
            return Task.CompletedTask;
        });
        return done.Task;
    }

    private void GiveUp(Reason why)
    {
        if (!_isUp) return;
        (_isUp, _whyLost) = (false, why);
        _isBack.TrySetResult();
        _post(new RunEvent.TunnelLost(why));
    }

    private async Task HearAsync()
    {
        await foreach (var next in _inOrder.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                await next().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                // The next word can be that the tunnel is gone, so it goes on whatever happens.
                _log($"Unexpected while hearing the helper: {error}");
            }
        }
    }

    private async Task TakeAsync(HelperEvent said)
    {
        switch (said)
        {
            case HelperEvent.CoreExited exited:
                _log($"The tunnel program ended with {exited.Code}, {exited.Problem}");
                if (exited.Problem == CoreProblem.Ipv6AddressRefused) Notice(ConnectionNotices.NoIpv6InTunnel);
                if (!_isUp || !_isBack.Task.IsCompleted) break;
                NoteThatItIsAway();
                _tell(now => now with { Tunnel = TunnelCarrying.No });
                if (_standing is { Request.Block: false }) Notice(ConnectionNotices.WereOutside);

                // Said first, because a look at a Tor that is paused sees no page.
                _post(new RunEvent.TunnelAway());
                await _engine.PauseAsync().ConfigureAwait(false);
                TellTorGone();
                break;

            case HelperEvent.StateChanged(var state):
                _tell(now => now.WithBlock(state.Blocking, state.BlocksOnlyApps));
                if (state.Tunnel == TunnelState.Running)
                {
                    _isUp = true;
                    if (!_isBack.TrySetResult()) break;

                    // It runs, and nobody has seen yet that it carries.
                    _isUncertain = true;
                    _tell(now => now with { Tunnel = TunnelCarrying.NotSure });
                    await _engine.GoOnAsync().ConfigureAwait(false);
                    _post(new RunEvent.TunnelBack());
                }
                else if (state.Tunnel == TunnelState.Off)
                {
                    GiveUp(new Reason(ReasonCode.TunnelStopped));
                }

                break;

            case HelperEvent.ListLeftOut(var name):
                _log($"The tunnel runs without the list {name}, because it could not be read");
                _tell(now => now with { ListsLeftOut = [.. now.ListsLeftOut.Union([name])] });
                break;

            // A helper that has just started has put back what an earlier one had left. What it could not it says next.
            // Its block it has left standing.
            case HelperEvent.Welcome(_, _, var state, _):
                _hasFoundBlock = state.Blocking != BlockState.Off;
                _tell(now => now.WithBlock(state.Blocking, state.BlocksOnlyApps) with { RepairNeeded = false, CleanUpNeeded = now.CleanUpNeeded && !now.RepairNeeded });
                break;

            case HelperEvent.NotUndone(var what):
                _log($"Not undone: {what}");
                TellLeftovers();
                break;

            case HelperEvent.LogLine(var text):
                if (_parts.Detail?.Until is not null || !Detail().IsMatch(text)) _log(text);
                break;
        }
    }

    private void Notice(ConnectionNotices notice) => _tell(now => now with { Notices = now.Notices | notice });

    private async Task SendTorReadyAsync()
    {
        if (await _parts.Host.TellTorReadyAsync(_isTorReady).ConfigureAwait(false) is { } problem) _log($"The tunnel did not take whether Tor is ready: {problem}");
    }

    /// <summary>It says several of these about each connection, and between them nobody finds what helps.</summary>
    [GeneratedRegex("^" + HelperEvent.LogLine.OfTheProgram + @"(?:[+-]\d{4} [\d-]+ [\d:]+ )?(?:TRACE|DEBUG|INFO)\b")]
    private static partial Regex Detail();
}
