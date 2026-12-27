using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>
/// What leads programs into Tor: our ports, the proxy of the system and the tunnel. Asked twice for the same it changes
/// nothing, so a reconnect leaves all of it alone, and nothing goes past Tor meanwhile.
/// </summary>
/// <param name="parts">What comes from outside.</param>
/// <param name="engine">Is paused while the tunnel is away.</param>
/// <param name="tell">Changes what is shown.</param>
/// <param name="post">Gets the news about the tunnel.</param>
/// <param name="isBlocked">Whether the block of an earlier connection still stands. Nothing could reach Tor through it.</param>
internal sealed class Cover(ConnectionParts parts, EngineSlot engine, Action<Func<Snapshot, Snapshot>> tell, Action<RunEvent> post, bool isBlocked) : IAsyncDisposable
{
    private readonly Entrances _entrances = new(parts.Network.ReadCards, parts.Time, parts.Log);
    private readonly SystemProxyKeeper _systemProxy = new(parts.SystemProxy, parts.IsListening, tell);
    private readonly TunnelKeeper _tunnel = new(parts.Tunnel, engine, tell, post, parts.Log);
    private bool _hasPermission;
    private bool _isStillBlocked = isBlocked;

    public LocalPorts? Ports => _entrances.Ports;

    public RoutingPlan? TunnelPlan => _tunnel.Plan;

    /// <summary>Asks for the rights that the tunnel needs, before anything else happens. All other ways need none (#84).</summary>
    public async Task<Reason?> AskPermissionAsync(ConnectionRequest request, CancellationToken cancel)
    {
        if (_hasPermission || !NeedsTunnel(request)) return null;
        tell(now => now with { State = new ConnectionState.NeedsPermission() });
        if (await parts.Tunnel.Host.AskPermissionAsync(cancel).ConfigureAwait(false) is { } refused) return refused;
        _hasPermission = true;
        return null;
    }

    /// <summary>What has to stand before Tor starts: the ports, and with the block the tunnel, so that nothing gets out at all until Tor is there.</summary>
    /// <param name="needs">What the user wants, and the names that the bridges need.</param>
    /// <param name="cancel">Ends it. What was begun is undone by the end.</param>
    public async Task<Reason?> PrepareAsync(TunnelNeeds needs, CancellationToken cancel)
    {
        await _entrances.OpenAsync(needs.Request).ConfigureAwait(false);
        var blocks = NeedsTunnel(needs.Request) && needs.Request.Block;
        if (!blocks && !_isStillBlocked) return null;
        if ((blocks ? await _tunnel.StartAsync(needs, cancel).ConfigureAwait(false) : await _tunnel.ReleaseAsync().ConfigureAwait(false)) is { } problem) return problem;
        _isStillBlocked = false;
        return null;
    }

    /// <summary>Real data comes through Tor: now programs are led there. Without the block also the tunnel comes only here, because it has to have something to lead to.</summary>
    public async Task<Reason?> CloseAsync(TunnelNeeds needs, CancellationToken cancel)
    {
        await _tunnel.TellTorReadyAsync(ready: true).ConfigureAwait(false);
        var needsTunnel = NeedsTunnel(needs.Request);
        if (needsTunnel)
        {
            if (await _tunnel.StartAsync(needs, cancel).ConfigureAwait(false) is { } problem) return problem;
            if (await _tunnel.CheckAsync(cancel).ConfigureAwait(false) is { } dead) return dead;
        }

        if (await _systemProxy.BeginAsync(needs.Request.Coverage, _entrances.Ports!, cancel).ConfigureAwait(false) is { } notSet) return notSet;

        if (needsTunnel) return null;

        // The old one goes only when the new one stands, else the browser would be out in the open for a moment.
        await _tunnel.EndAsync(keepBlock: false).ConfigureAwait(false);

        // It may have been away just now, and Tor waits for it.
        await engine.GoOnAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>Tor does not answer any more, or will be another one.</summary>
    public Task LoseTorAsync() => _tunnel.TellTorReadyAsync(ready: false);

    /// <summary>After the tunnel program has started again, whether it carries.</summary>
    public async Task<Reason?> CheckTunnelAsync(CancellationToken cancel)
    {
        await _tunnel.TellTorReadyAsync(ready: true).ConfigureAwait(false);
        return await _tunnel.CheckAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>One look at what other programs may have changed. If the system does not answer, there is another one soon.</summary>
    public async Task LookAsync(CancellationToken cancel)
    {
        try
        {
            await _systemProxy.LookAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            parts.Log($"The system proxy could not be read: {error.GetType().Name}");
        }
    }

    // The three parts of the end. The run puts them on its undo stack one by one, so that one that fails does not stop the others.
    public Task EndSystemProxyAsync() => _systemProxy.EndAsync();

    public async Task EndTunnelAsync(bool keepBlock)
    {
        await _tunnel.EndAsync(keepBlock).ConfigureAwait(false);
        if (keepBlock || !_isStillBlocked) return;
        if (await _tunnel.ReleaseAsync().ConfigureAwait(false) is { } problem) throw new ReasonException(problem);
    }

    public async ValueTask DisposeAsync()
    {
        await _tunnel.DisposeAsync().ConfigureAwait(false);
        await _entrances.DisposeAsync().ConfigureAwait(false);
    }

    private static bool NeedsTunnel(ConnectionRequest request) => request.Coverage is Coverage.SomeApps or Coverage.WholeComputer;
}
