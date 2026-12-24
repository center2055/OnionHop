using OnionHopV3.Core;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>
/// Regression coverage for the full-system DNS-over-Tor decision. The bug (v3.0.0) forced all system
/// DNS through Tor in "Local proxy only" scope, where system traffic is direct — breaking name
/// resolution for every app on the machine. These pin the rule: full DNS-over-Tor applies only when
/// the system proxy is genuinely carrying traffic through Tor.
/// </summary>
public sealed class OnionHopClientDnsScopeTests
{
    private static OnionHopConnectOptions Options(string scope, bool applyProxy, bool fullDns) =>
        new()
        {
            ProxyScopeMode = scope,
            ApplySystemProxyOnConnect = applyProxy,
            FullDnsOverTor = fullDns
        };

    [Fact]
    public void SystemScope_ProxyApplied_FullDns_RoutesAllDns()
    {
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: true);
        Assert.True(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: false));
    }

    [Fact]
    public void SystemSocksScope_ProxyApplied_FullDns_RoutesAllDns()
    {
        var options = Options(OnionHopConnectOptions.ProxyScopeSystemSocks, applyProxy: true, fullDns: true);
        Assert.True(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: false));
    }

    [Fact]
    public void LocalOnlyScope_FullDns_DoesNotRouteAllDns()
    {
        // The regression: local-only never installs a system proxy, so system DNS must stay direct.
        var options = Options(OnionHopConnectOptions.ProxyScopeLocalOnly, applyProxy: true, fullDns: true);
        Assert.False(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: false));
    }

    [Fact]
    public void SystemScope_ProxyNotApplied_DoesNotRouteAllDns()
    {
        // Proxy pre-set OFF => system traffic is direct => pinning DNS to Tor would strand lookups.
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: false, fullDns: true);
        Assert.False(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: false));
    }

    [Fact]
    public void TunMode_DoesNotApplySystemWideRule()
    {
        // TUN core handles DNS inside the tunnel; the system-wide NRPT rule must not also fire.
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: true);
        Assert.False(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: true));
    }

    // Only classic Tor answers DNS queries. With Arti the rule pointed at a port nobody listens on, and
    // no program outside the proxy could look up a name any more.
    [Theory]
    [InlineData(OnionHopConnectOptions.TorEngineArti)]
    [InlineData(OnionHopConnectOptions.TorEngineArtiHop)]
    [InlineData("ArtiHop")]
    public void Engines_without_a_DNS_port_get_no_DNS_rule(string engine)
    {
        var log = new List<string>();
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: true) with
        {
            TorEngineMode = engine,
            OnionDnsProxyEnabled = true
        };

        var used = OnionHopClient.WithoutUnansweredDns(options, log.Add);

        Assert.False(used.OnionDnsProxyEnabled);
        Assert.False(OnionHopClient.ShouldRouteAllSystemDnsOverTor(used, isTunMode: false));
        Assert.Contains("DNS leak protection needs the Classic engine", Assert.Single(log));
        // The app and the client both ask, so the second time must be silent.
        Assert.Same(used, OnionHopClient.WithoutUnansweredDns(used, log.Add));
        Assert.Single(log);
    }

    [Fact]
    public void Classic_Tor_keeps_the_DNS_rule_also_when_it_steps_in_for_Arti()
    {
        var classic = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: true) with { OnionDnsProxyEnabled = true };
        // Arti cannot use an upstream proxy, so classic Tor runs instead.
        var artiBehindProxy = classic with
        {
            TorEngineMode = OnionHopConnectOptions.TorEngineArti,
            UpstreamProxyEnabled = true,
            UpstreamProxyHost = "192.0.2.1"
        };

        Assert.Same(classic, OnionHopClient.WithoutUnansweredDns(classic, Assert.Fail));
        Assert.Same(artiBehindProxy, OnionHopClient.WithoutUnansweredDns(artiBehindProxy, Assert.Fail));
    }

    [Fact]
    public void FullDnsOff_NeverRoutesAllDns()
    {
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: false);
        Assert.False(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: false));
    }
}
