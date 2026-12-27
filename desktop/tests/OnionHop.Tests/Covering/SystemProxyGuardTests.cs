using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;

namespace OnionHop.Tests.Covering;

/// <summary>
/// The whole table for the proxy of the system. An old one of ours is removed, one of somebody else is never touched
/// behind the user's back, and one that got lost is put back once (3.7.5, 3.13).
/// </summary>
public sealed class SystemProxyGuardTests
{
    public static TheoryData<ProxyMoment, ProxyOwner, bool, ProxyStep> Table => new()
    {
        // Moment, owner, "only my browser", what to do.
        { ProxyMoment.ProgramStart, ProxyOwner.Nobody, true, ProxyStep.Nothing },
        { ProxyMoment.ProgramStart, ProxyOwner.Own, true, ProxyStep.Nothing },
        { ProxyMoment.ProgramStart, ProxyOwner.OwnOld, true, ProxyStep.PutBack },
        { ProxyMoment.ProgramStart, ProxyOwner.Foreign, true, ProxyStep.Nothing },
        { ProxyMoment.Connected, ProxyOwner.Nobody, true, ProxyStep.Set },
        { ProxyMoment.Connected, ProxyOwner.Own, true, ProxyStep.Set },
        { ProxyMoment.Connected, ProxyOwner.OwnOld, true, ProxyStep.Set },
        { ProxyMoment.Connected, ProxyOwner.Foreign, true, ProxyStep.Set },
        { ProxyMoment.WhileConnected, ProxyOwner.Nobody, true, ProxyStep.Set },
        { ProxyMoment.WhileConnected, ProxyOwner.Own, true, ProxyStep.Nothing },
        { ProxyMoment.WhileConnected, ProxyOwner.OwnOld, true, ProxyStep.Set },
        { ProxyMoment.WhileConnected, ProxyOwner.Foreign, true, ProxyStep.Warn },
        { ProxyMoment.End, ProxyOwner.Nobody, true, ProxyStep.PutBack },
        { ProxyMoment.End, ProxyOwner.Own, true, ProxyStep.PutBack },
        { ProxyMoment.End, ProxyOwner.OwnOld, true, ProxyStep.PutBack },
        { ProxyMoment.End, ProxyOwner.Foreign, true, ProxyStep.PutBack },
        { ProxyMoment.ProgramStart, ProxyOwner.OwnOld, false, ProxyStep.PutBack },
        { ProxyMoment.ProgramStart, ProxyOwner.Foreign, false, ProxyStep.Nothing },
        { ProxyMoment.Connected, ProxyOwner.Nobody, false, ProxyStep.Nothing },
        { ProxyMoment.Connected, ProxyOwner.OwnOld, false, ProxyStep.PutBack },
        { ProxyMoment.WhileConnected, ProxyOwner.Nobody, false, ProxyStep.Nothing },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Every_case_has_one_answer(ProxyMoment moment, ProxyOwner owner, bool onlyBrowser, ProxyStep step)
    {
        Coverage[] others = [new Coverage.PortOnly(), new Coverage.SomeApps([]), new Coverage.WholeComputer([])];

        Assert.All(
            onlyBrowser ? [new Coverage.Browser(), new Coverage.Browser(SocksOnly: true)] : others,
            coverage => Assert.Equal(step, SystemProxyGuard.Decide(moment, owner, coverage, wasPutBack: false)));
    }

    /// <summary>The tunnel sees only the program behind that proxy. Whoever wants only the ports has nothing to do with it (3.7.5).</summary>
    [Theory]
    [InlineData(ProxyMoment.Connected)]
    [InlineData(ProxyMoment.WhileConnected)]
    public void With_a_tunnel_the_proxy_of_somebody_else_is_told(ProxyMoment moment)
    {
        Coverage[] byTunnel = [new Coverage.SomeApps([]), new Coverage.WholeComputer([])];
        Assert.All(byTunnel, coverage => Assert.Equal(ProxyStep.Warn, SystemProxyGuard.Decide(moment, ProxyOwner.Foreign, coverage, wasPutBack: false)));
        Assert.Equal(ProxyStep.Nothing, SystemProxyGuard.Decide(moment, ProxyOwner.Foreign, new Coverage.PortOnly(), wasPutBack: false));
    }

    /// <summary>Whoever takes it away twice means it, and a fight would last forever.</summary>
    [Theory]
    [InlineData(ProxyOwner.Nobody, ProxyStep.Warn)]
    [InlineData(ProxyOwner.Foreign, ProxyStep.Warn)]
    [InlineData(ProxyOwner.Own, ProxyStep.Nothing)]
    public void A_proxy_that_got_lost_is_put_back_only_once(ProxyOwner owner, ProxyStep step) =>
        Assert.Equal(step, SystemProxyGuard.Decide(ProxyMoment.WhileConnected, owner, new Coverage.Browser(), wasPutBack: true));

    [Theory]
    [InlineData(null, null, null, ProxyOwner.Nobody)]
    [InlineData("127.0.0.1:9080", "127.0.0.1:9050", null, ProxyOwner.Own)]

    // Of a session that has crashed. Ports up to 30 further mean that the first ones were in use then.
    [InlineData("127.0.0.1:9081", "127.0.0.1:9051", null, ProxyOwner.OwnOld)]
    [InlineData("127.0.0.1:9110", "127.0.0.1:9080", null, ProxyOwner.OwnOld)]
    [InlineData("127.0.0.1:9081", "127.0.0.1:9051", SystemProxyGuard.Searched, ProxyOwner.OwnOld)]
    [InlineData(null, "127.0.0.1:9051", null, ProxyOwner.OwnOld)]

    // Somebody listens at 9060 and 9090: another OnionHop, or a Tor that the user runs.
    [InlineData("127.0.0.1:9081", "127.0.0.1:9060", null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9090", "127.0.0.1:9051", null, ProxyOwner.Foreign)]
    [InlineData(null, "127.0.0.1:9060", null, ProxyOwner.Foreign)]

    // Of companies and of other programs on this computer.
    [InlineData("proxy.example:8080", null, null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:8080", "127.0.0.1:1080", null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9081", null, null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9111", "127.0.0.1:9051", null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9081", "127.0.0.1:9081", null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9081", "127.0.0.1:9150", null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9081 proxy.example:8080", "127.0.0.1:9051", null, ProxyOwner.Foreign)]
    [InlineData("127.0.0.1:9080", "127.0.0.1:9050", "http://proxy.example/x.pac", ProxyOwner.Foreign)]
    [InlineData(null, null, "http://proxy.example/x.pac", ProxyOwner.Foreign)]
    public void The_owner_is_known(string? http, string? socks, string? autoConfigUrl, ProxyOwner owner)
    {
        var own = SystemProxyGuard.Own(new LocalPorts(9050, 9080, []), socksOnly: false);

        Assert.Equal(owner, SystemProxyGuard.OwnerOf(new ProxyState(http, socks, autoConfigUrl), own, port => port is 9060 or 9090));
    }

    [Theory]
    [InlineData(9080, false, "127.0.0.1:9080")]
    [InlineData(9080, true, null)]
    [InlineData(null, false, null)]
    public void SOCKS_only_leaves_out_the_HTTP_proxy(int? http, bool socksOnly, string? shown) =>
        Assert.Equal(new ProxyState(shown, "127.0.0.1:9050", null), SystemProxyGuard.Own(new LocalPorts(9050, http, []), socksOnly));
}
