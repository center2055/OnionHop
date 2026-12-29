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
    /// <summary>Windows takes back its question after two minutes, others never. The rest is for the helper, which may start slowly.</summary>
    private static readonly TimeSpan TimeForPermission = TimeSpan.FromMinutes(4);

    private readonly Entrances _entrances = new(parts.Network.ReadCards, parts.Time, parts.Log);
    private readonly SystemProxyKeeper _systemProxy = new(parts.SystemProxy, parts.IsListening, tell, parts.Log);
    private readonly TunnelKeeper _tunnel = new(parts.Tunnel, engine, tell, post, parts.Log);

    private bool _isStillBlocked = isBlocked;

    public LocalPorts? Ports => _entrances.Ports;

    public RoutingPlan? TunnelPlan => _tunnel.Plan;

    /// <summary>Whether a tunnel stands that will not be told anything new for this request, such as the names of other bridges.</summary>
    public bool KeepsTunnel(ConnectionRequest request) => _tunnel.Fits(request);

    /// <summary>Whether a tunnel stands that has to begin again for this request.</summary>
    public bool HasOldPlanFor(ConnectionRequest request) => NeedsTunnel(request) && _tunnel.HasOldPlanFor(request);

    /// <summary>Whether the tunnel that stands knows all of this, also the names of devices in the network of now.</summary>
    public bool FitsTunnel(TunnelNeeds needs) => !NeedsTunnel(needs.Request) || _tunnel.Fits(needs);

    /// <summary>A new plan is in place and the news about it is on its way, with which Tor goes on.</summary>
    public bool IsTunnelComingBack => _tunnel.IsComingBack;

    /// <summary>Whether it is still open that the tunnel carries.</summary>
    public bool IsTunnelUncertain => _tunnel.IsUncertain;

    /// <summary>Why programs cannot be led into Tor in this way at all. Null: it can be tried.</summary>
    public static Reason? WhyNot(ConnectionRequest request, TunnelParts tunnel) => NeedsTunnel(request) ? tunnel.WhyNot(request) : null;

    /// <summary>
    /// Whether the user has to be asked for admin rights first. All ways but the tunnel need none (#84), but nothing gets to Tor
    /// through an old block, and only an administrator can lift it.
    /// </summary>
    public bool NeedsPermission(ConnectionRequest request) => !_tunnel.HasPermission && (_isStillBlocked || NeedsTunnel(request));

    public async Task<Reason?> AskPermissionAsync(CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(TimeForPermission, parts.Time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        try
        {
            var refusal = await _tunnel.AskPermissionAsync(over.Token).ConfigureAwait(false);
            if (refusal is null && _tunnel.Plan is null) _isStillBlocked |= _tunnel.HasFoundBlock;
            return refusal;
        }
        catch (OperationCanceledException) when (late.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            return new Reason(ReasonCode.AdminDeclined, "Nobody has answered the question");
        }
    }

    /// <summary>
    /// What has to stand before Tor starts: the ports, and with the block the tunnel, so that nothing gets out at all until
    /// Tor is there. A tunnel that stands already has to know new bridges before Tor looks for them.
    /// </summary>
    /// <param name="needs">What the user wants, and the names that the bridges need.</param>
    /// <param name="cancel">Ends it. What was begun is undone by the end.</param>
    public async Task<Reason?> PrepareAsync(TunnelNeeds needs, CancellationToken cancel)
    {
        await _entrances.OpenAsync(needs.Request).ConfigureAwait(false);

        // A tunnel that was broken off comes back only for somebody who wants it, and a new Tor would wait for it.
        if (!NeedsTunnel(needs.Request)) await engine.GoOnAsync().ConfigureAwait(false);
        Reason? problem = null;
        if (Blocks(needs.Request) || (NeedsTunnel(needs.Request) && _tunnel.Plan is not null)) problem = await _tunnel.StartAsync(needs, cancel).ConfigureAwait(false);
        else if (_isStillBlocked) problem = await _tunnel.ReleaseAsync().ConfigureAwait(false);
        if (problem is null) _isStillBlocked = false;
        return problem;
    }

    /// <summary>Real data comes through Tor: now programs are led there. Without the block also the tunnel comes only here, because it has to have something to lead to.</summary>
    public async Task<Reason?> CloseAsync(TunnelNeeds needs, CancellationToken cancel)
    {
        var needsTunnel = NeedsTunnel(needs.Request);
        if (needsTunnel)
        {
            if (await _tunnel.StartAsync(needs, cancel).ConfigureAwait(false) is { } problem) return problem;
            if (!_tunnel.IsComingBack && await CheckTunnelAsync(cancel).ConfigureAwait(false) is { } dead) return dead;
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
    public void LoseTor() => _tunnel.TellTorGone();

    /// <summary>Whether the tunnel carries, now that Tor can answer.</summary>
    public async Task<Reason?> CheckTunnelAsync(CancellationToken cancel)
    {
        await _tunnel.TellTorReadyAsync(cancel).ConfigureAwait(false);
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

    /// <param name="wanted">What the user wants by now. A block that he has just switched off does not stay.</param>
    /// <param name="byUser">Then nothing stays. After a failure a block does, and one of an earlier connection in any case.</param>
    public async Task EndTunnelAsync(ConnectionRequest wanted, bool byUser)
    {
        await _tunnel.EndAsync(keepBlock: !byUser && Blocks(wanted)).ConfigureAwait(false);
        if (!byUser || !_isStillBlocked) return;
        if (await _tunnel.ReleaseAsync().ConfigureAwait(false) is { } problem) throw new ReasonException(problem);
    }

    public async ValueTask DisposeAsync()
    {
        await _tunnel.DisposeAsync().ConfigureAwait(false);
        await _entrances.DisposeAsync().ConfigureAwait(false);
    }

    private static bool Blocks(ConnectionRequest request) => request.Block && NeedsTunnel(request);

    private static bool NeedsTunnel(ConnectionRequest request) => request.Coverage is Coverage.SomeApps or Coverage.WholeComputer;
}
