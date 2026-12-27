using System.Threading.Channels;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>
/// The tunnel of one connection. It starts and ends it, and hears what the helper says by itself. When the tunnel program
/// ends, Tor is paused at once and goes on when the program is back: a Tor that is left alone meanwhile loses all its
/// connections, blames its relays and can need minutes.
/// </summary>
internal sealed class TunnelKeeper : IAsyncDisposable
{
    private readonly TunnelParts _parts;
    private readonly EngineSlot _engine;
    private readonly Action<Func<Snapshot, Snapshot>> _tell;
    private readonly Action<RunEvent> _post;
    private readonly Action<string> _log;
    private readonly Channel<HelperEvent> _said = Channel.CreateUnbounded<HelperEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _hearing;
    private volatile Standing? _standing;
    private volatile bool _isTorReady;

    /// <summary>The helper has said that the tunnel runs, or has started it for us. Only then its end is news.</summary>
    private volatile bool _isUp;

    private sealed record Standing(RoutingPlan Plan, ConnectionRequest Request);

    /// <param name="parts">The helper and what goes with it.</param>
    /// <param name="engine">Is paused while the tunnel program is away.</param>
    /// <param name="tell">Changes what is shown.</param>
    /// <param name="post">Gets the news that the tunnel is back, or lost for good.</param>
    /// <param name="log">Gets lines that are not cleaned yet.</param>
    public TunnelKeeper(TunnelParts parts, EngineSlot engine, Action<Func<Snapshot, Snapshot>> tell, Action<RunEvent> post, Action<string> log)
    {
        (_parts, _engine, _tell, _post, _log) = (parts, engine, tell, post, log);
        _hearing = HearAsync();
        _parts.Host.Happened += Hear;
    }

    public RoutingPlan? Plan => _standing?.Plan;

    /// <summary>Starts the tunnel, or gives it a new plan if the user has changed something. A tunnel that fits is not touched.</summary>
    /// <returns>Null: it stands, and with the block nothing gets past it.</returns>
    public async Task<Reason?> StartAsync(TunnelNeeds needs, CancellationToken cancel)
    {
        var (request, before) = (needs.Request, _standing);
        if (before is not null && !RequestChange.Between(before.Request, request).Tunnel) return null;

        // Noted before the change, because a tunnel that only half stands has to be undone as well.
        var plan = _parts.Plan(needs);
        _isUp = false;
        _standing = new Standing(plan, request);
        if (await _parts.Host.StartAsync(plan, request.Block, cancel).ConfigureAwait(false) is { } problem) return problem;
        if (before is { Request.Block: true } && !request.Block && await ReleaseAsync().ConfigureAwait(false) is { } closed) return closed;

        _isUp = true;
        _tell(now => now with { TrafficBlocked = request.Block, Notices = now.Notices & ~ConnectionNotices.BlockDamaged });
        await SendTorReadyAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>The block of an earlier connection, which has failed. Nothing could reach Tor through it.</summary>
    public async Task<Reason?> ReleaseAsync()
    {
        if (await _parts.Host.ReleaseBlockAsync().ConfigureAwait(false) is { } problem) return problem;
        _tell(now => now with { TrafficBlocked = false, Notices = now.Notices & ~ConnectionNotices.BlockDamaged });
        return null;
    }

    /// <summary>Whether Tor can answer right now. The tunnel asks it for addresses only then.</summary>
    public async Task TellTorReadyAsync(bool ready)
    {
        if (_isTorReady == ready) return;
        _isTorReady = ready;
        if (_standing is not null) await SendTorReadyAsync().ConfigureAwait(false);
    }

    /// <summary>Whether requests really go through it. One that does not carry is worse than none, because it looks like one (#83).</summary>
    public async Task<Reason?> CheckAsync(CancellationToken cancel)
    {
        if (_standing is not { } standing) return null;
        var carrying = await _parts.Check(standing.Plan, cancel).ConfigureAwait(false);
        _tell(now => now with { Tunnel = carrying });
        return carrying == TunnelCarrying.No ? new Reason(ReasonCode.TunnelNotCarrying) : null;
    }

    /// <summary>Takes the tunnel away. Does nothing if there is none.</summary>
    /// <param name="keepBlock">After a failure: nothing gets out until the user says so.</param>
    /// <exception cref="ReasonException">Something of it is still there.</exception>
    public async Task EndAsync(bool keepBlock)
    {
        if (_standing is null) return;
        _isUp = false;
        var keeps = keepBlock && _standing.Request.Block;
        _standing = null;
        if (await _parts.Host.StopAsync(keeps).ConfigureAwait(false) is { } problem) throw new ReasonException(problem);
        _tell(now => now with
        {
            Tunnel = TunnelCarrying.NotApplicable,
            TrafficBlocked = keeps && now.TrafficBlocked,
            Notices = keeps ? now.Notices : now.Notices & ~ConnectionNotices.BlockDamaged,
        });
    }

    public async ValueTask DisposeAsync()
    {
        _parts.Host.Happened -= Hear;
        _said.Writer.TryComplete();
        await _hearing.ConfigureAwait(false);
    }

    private void Hear(HelperEvent said) => _said.Writer.TryWrite(said);

    private async Task HearAsync()
    {
        var isAway = false;
        await foreach (var said in _said.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            switch (said)
            {
                case HelperEvent.CoreExited exited:
                    isAway = true;
                    _log($"The tunnel program ended with {exited.Code}, {exited.Problem}");
                    await _engine.PauseAsync().ConfigureAwait(false);
                    await TellTorReadyAsync(ready: false).ConfigureAwait(false);
                    if (_isUp) _tell(now => now with { Tunnel = TunnelCarrying.No });
                    break;

                case HelperEvent.StateChanged(var state):
                    ShowBlock(state.Blocking);
                    if (state.Tunnel == TunnelState.Running)
                    {
                        _isUp = true;
                        if (!isAway) break;
                        isAway = false;
                        await _engine.GoOnAsync().ConfigureAwait(false);
                        _post(new RunEvent.TunnelBack());
                    }
                    else if (state.Tunnel == TunnelState.Off && _isUp)
                    {
                        _isUp = false;
                        _post(new RunEvent.TunnelLost(new Reason(ReasonCode.TunnelStopped)));
                    }

                    break;

                case HelperEvent.ListLeftOut(var name):
                    _log($"The tunnel runs without the list {name}, because it could not be read");
                    break;

                case HelperEvent.LogLine(var text):
                    _log(text);
                    break;
            }
        }
    }

    private void ShowBlock(BlockState block) => _tell(now => now with
    {
        TrafficBlocked = block == BlockState.On,
        Notices = block == BlockState.Damaged ? now.Notices | ConnectionNotices.BlockDamaged : now.Notices & ~ConnectionNotices.BlockDamaged,
    });

    private async Task SendTorReadyAsync()
    {
        if (await _parts.Host.TellTorReadyAsync(_isTorReady).ConfigureAwait(false) is { } problem) _log($"The tunnel did not take whether Tor is ready: {problem}");
    }
}
