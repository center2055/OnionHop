using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Covering;

/// <summary>
/// Points the system at our ports for as long as a connection lasts, and looks now and then whether that is still so. With
/// a tunnel it only sees to it that no other proxy takes programs elsewhere.
/// <see cref="SystemProxyGuard"/> decides what happens.
/// </summary>
internal sealed class SystemProxyKeeper(ISystemProxy proxy, Func<int, bool> isListening, Action<Func<Snapshot, Snapshot>> tell, Action<string> log)
{
    private Pointed? _pointed;
    private bool _wasPutBack;
    private bool _isTouched;

    /// <summary>Set while programs are led by a tunnel.</summary>
    private Coverage? _byTunnel;

    private sealed record Pointed(LocalPorts Ports, Coverage.Browser Coverage);

    /// <summary>Right after real data came through Tor. Null: it is as it should be.</summary>
    public async Task<Reason?> BeginAsync(Coverage coverage, LocalPorts ports, CancellationToken cancel)
    {
        try
        {
            if (coverage is Coverage.Browser browser) return await PointAsync(new Pointed(ports, browser), cancel).ConfigureAwait(false);
            await LeaveAsync(coverage, cancel).ConfigureAwait(false);
        }
        catch (IOException error)
        {
            if (coverage is Coverage.Browser) return new Reason(ReasonCode.SystemProxyNotSet, error.Message);

            // This way needs no proxy. One that points at us goes on through Tor, and the end tries it again.
            log($"The system proxy could not be put back: {error.Message}");
        }

        return null;
    }

    /// <summary>One look while connected. Puts back what got lost, but only once: whoever takes it away twice means it.</summary>
    public async Task LookAsync(CancellationToken cancel)
    {
        if (_byTunnel is not null) await LookForOthersAsync(_byTunnel, cancel).ConfigureAwait(false);
        if (_pointed is not { } pointed) return;
        var step = SystemProxyGuard.Decide(ProxyMoment.WhileConnected, await OwnerAsync(cancel).ConfigureAwait(false), pointed.Coverage, _wasPutBack);
        if (step == ProxyStep.Set)
        {
            _wasPutBack = true;
            if (await SetAsync(pointed, cancel).ConfigureAwait(false) is not null) step = ProxyStep.Warn;
        }

        Notice(ConnectionNotices.SystemProxyTakenAway, step == ProxyStep.Warn);
        tell(now => now with { SystemProxyOn = step != ProxyStep.Warn });
    }

    /// <summary>Everything as before. Does nothing if nothing was changed.</summary>
    /// <exception cref="IOException">It could not be put back.</exception>
    public async Task EndAsync()
    {
        if (!_isTouched) return;
        await proxy.RestoreAsync().ConfigureAwait(false);
        (_pointed, _byTunnel, _isTouched) = (null, null, false);
        tell(now => now with { SystemProxyOn = false, Notices = now.Notices & ~ConnectionNotices.SystemProxyTakenAway });
    }

    private async Task<Reason?> PointAsync(Pointed wanted, CancellationToken cancel)
    {
        _byTunnel = null;
        Notice(ConnectionNotices.ForeignProxy, isOn: false);
        if (_pointed == wanted) return null;
        if (await proxy.ReadAsync(cancel).ConfigureAwait(false) is null)
        {
            // Nothing on this computer follows such a setting, so nothing goes past Tor that should not.
            Notice(ConnectionNotices.NoDesktop, isOn: true);
            return null;
        }

        _wasPutBack = false;
        return await SetAsync(wanted, cancel).ConfigureAwait(false);
    }

    private async Task LeaveAsync(Coverage coverage, CancellationToken cancel)
    {
        Notice(ConnectionNotices.NoDesktop, isOn: false);
        var needsTunnel = coverage is Coverage.SomeApps or Coverage.WholeComputer;
        if (_byTunnel is null || !needsTunnel)
        {
            await EndAsync().ConfigureAwait(false);
            var owner = await OwnerAsync(cancel).ConfigureAwait(false);
            if (SystemProxyGuard.Decide(ProxyMoment.Connected, owner, coverage, _wasPutBack) == ProxyStep.PutBack) await proxy.RestoreAsync().ConfigureAwait(false);
        }

        if (!needsTunnel)
        {
            Notice(ConnectionNotices.ForeignProxy, isOn: false);
            return;
        }

        if (_byTunnel is null)
        {
            (_byTunnel, _isTouched) = (coverage, true);
            if (await proxy.StopSearchAsync(cancel).ConfigureAwait(false) is { } problem) log($"The system goes on searching for a proxy: {problem}");
        }

        await LookForOthersAsync(coverage, cancel).ConfigureAwait(false);
    }

    private async Task LookForOthersAsync(Coverage coverage, CancellationToken cancel)
    {
        var owner = await OwnerAsync(cancel).ConfigureAwait(false);
        Notice(ConnectionNotices.ForeignProxy, SystemProxyGuard.Decide(ProxyMoment.WhileConnected, owner, coverage, _wasPutBack) == ProxyStep.Warn);
    }

    private async Task<Reason?> SetAsync(Pointed wanted, CancellationToken cancel)
    {
        // Noted before the change, because one that only half succeeds has to be undone as well.
        _isTouched = true;
        if (await proxy.SetAsync(wanted.Ports, wanted.Coverage.SocksOnly, cancel).ConfigureAwait(false) is { } problem) return problem;
        _pointed = wanted;
        tell(now => now with { SystemProxyOn = true });
        return null;
    }

    private async Task<ProxyOwner> OwnerAsync(CancellationToken cancel)
    {
        var own = _pointed is { } pointed ? SystemProxyGuard.Own(pointed.Ports, pointed.Coverage.SocksOnly) : null;
        return await proxy.ReadAsync(cancel).ConfigureAwait(false) is { } now ? SystemProxyGuard.OwnerOf(now, own, isListening) : ProxyOwner.Nobody;
    }

    private void Notice(ConnectionNotices notice, bool isOn) =>
        tell(now => now with { Notices = isOn ? now.Notices | notice : now.Notices & ~notice });
}
