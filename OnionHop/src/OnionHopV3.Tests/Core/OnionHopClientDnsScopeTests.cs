using OnionHopV3.Core;
using OnionHopV3.Core.Tor;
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

    // Without the rule for all lookups, Chrome and Edge ask the provider for every website in this scope.
    [Theory]
    [InlineData(OnionHopConnectOptions.ProxyScopeSystemSocks, true, true, true)]
    [InlineData(OnionHopConnectOptions.ProxyScopeSystemSocks, true, false, false)]
    [InlineData(OnionHopConnectOptions.ProxyScopeSystemSocks, false, true, false)]
    [InlineData(OnionHopConnectOptions.ProxyScopeSystem, true, true, false)]
    public void The_log_warns_when_browsers_look_up_names_themselves(string scope, bool applyProxy, bool isWindows, bool warns)
    {
        var text = OnionHopClient.DescribeLookupsOfBrowsers(Options(scope, applyProxy, fullDns: true), isWindows);

        Assert.Equal(warns, text.StartsWith("WARNING", StringComparison.Ordinal));
        Assert.Equal(!warns, text.Contains("resolved by Tor", StringComparison.Ordinal));
    }

    // The proxy came back on and the rule did not: the permission prompt was declined, say.
    [Fact]
    public async Task The_log_says_when_DNS_leak_protection_did_not_come_back_with_the_proxy()
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var log = new List<string>();
        using var client = FakeAdminHelper.CreateConnectedClient(
            Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: true) with { OnionDnsProxyEnabled = true }, []);
        FakeAdminHelper.HelperOf(client).StartHelperForTests = _ => false;
        FakeAdminHelper.Set(client, "_activeDnsPort", 53);
        FakeAdminHelper.Set(client, "_activeDnsBindAddress", "127.0.0.1");
        client.Log += (_, line) => log.Add(line);

        await FakeAdminHelper.CallAsync(client, "ApplyOnionDnsProxyAsync");

        Assert.Contains(log, line => line.StartsWith("WARNING: DNS leak protection could not be switched on again.", StringComparison.Ordinal));
    }

    private const string Fingerprint = "A143C79FF77B4354E98907944F8B1966C30DBC58";

    // With the rule for all lookups, a transport that looks up its web server or resolver asks the Tor it
    // is meant to connect.
    [Theory]
    [InlineData("obfs4 192.0.2.10:443 " + Fingerprint + " cert=abc iat-mode=0", false)]
    [InlineData("Bridge obfs4 [2001:db8::10]:443 " + Fingerprint + " cert=abc iat-mode=0", false)]
    [InlineData("192.0.2.10:9001 " + Fingerprint, false)]
    [InlineData("192.0.2.10:9001", false)]
    [InlineData("webtunnel 192.0.2.10:443 " + Fingerprint + " url=https://bridge.example/path ver=0.0.1", true)]
    [InlineData("snowflake 192.0.2.3:80 " + Fingerprint + " url=https://broker.example/ fronts=front.example", true)]
    [InlineData("meek_lite 192.0.2.18:80 url=https://front.example/", true)]
    [InlineData("conjure 192.0.2.20:80 url=https://registration.example/api", true)]
    [InlineData("dnstt 192.0.2.30:53 " + Fingerprint + " doh=https://resolver.example/dns-query", true)]
    [InlineData("obfs4 bridge.example:443 " + Fingerprint + " cert=abc iat-mode=0", true)]
    [InlineData("newtransport 192.0.2.40:443 " + Fingerprint, true)]
    public void Only_bridges_dialed_at_their_address_need_no_lookup(string line, bool needsLookup)
    {
        Assert.Equal(needsLookup, TorBridgeManager.BridgesNeedLookups([line]));
        // Tor may use any of them.
        Assert.True(TorBridgeManager.BridgesNeedLookups([$"192.0.2.99:9001 {Fingerprint}", "snowflake 192.0.2.3:80", line]));
    }

    // "obfs4" and "custom" are what a list of one's own runs as, whatever is in it.
    [Theory]
    [InlineData("obfs4", "obfs4 192.0.2.10:443 " + Fingerprint + " cert=abc iat-mode=0", true)]
    [InlineData("obfs4", "webtunnel 192.0.2.10:443 " + Fingerprint + " url=https://bridge.invalid/path ver=0.0.1", false)]
    [InlineData("custom", "snowflake 192.0.2.3:80 " + Fingerprint + " fingerprint=" + Fingerprint + " url=https://broker.invalid/ ice=stun:stun.invalid:3478", false)]
    [InlineData("custom", "192.0.2.10:9001 " + Fingerprint, true)]
    public async Task The_bridges_in_use_decide_about_the_rule_not_the_chosen_type(string type, string ownList, bool allLookups)
    {
        if (!FakeAdminHelper.IsUsed)
        {
            return;
        }

        var helpers = new List<FakeAdminHelper>();
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: false, fullDns: true) with
        {
            OnionDnsProxyEnabled = true,
            UseTorBridges = true,
            SelectedBridgeType = type,
            BridgeSourceMode = OnionHopConnectOptions.BridgeSourceCustom,
            CustomBridges = ownList
        };
        using var client = FakeAdminHelper.CreateConnectedClient(options, helpers);
        var log = new List<string>();
        client.Log += (_, line) => log.Add(line);

        // Tor itself is not started: the attempt ends as soon as its bridges are known.
        client.BridgesApplied += (_, _) => throw new OperationCanceledException();
        await Assert.ThrowsAsync<OperationCanceledException>(() => FakeAdminHelper.CallAsync(client, "StartTorAsync", options, CancellationToken.None));

        // What happens when the system proxy is switched on during the session.
        FakeAdminHelper.Set(client, "_activeDnsPort", 53);
        FakeAdminHelper.Set(client, "_activeDnsBindAddress", "127.0.0.1");
        await FakeAdminHelper.CallAsync(client, "ApplyOnionDnsProxyAsync");

        Assert.Equal(allLookups, Assert.Single(helpers).LastDnsRuleIsForAll);
        Assert.Equal(allLookups ? 0 : 1, log.Count(line => line.StartsWith("DNS leak protection:", StringComparison.Ordinal)));
        helpers[0].Dispose();
    }

    [Fact]
    public void FullDnsOff_NeverRoutesAllDns()
    {
        var options = Options(OnionHopConnectOptions.ProxyScopeSystem, applyProxy: true, fullDns: false);
        Assert.False(OnionHopClient.ShouldRouteAllSystemDnsOverTor(options, isTunMode: false));
    }
}
