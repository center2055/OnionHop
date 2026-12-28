using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tests.Bridges;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Settings;

public sealed class RequestFromTests
{
    private const string Relay = Sample.Fingerprint;

    /// <summary>What has to be set besides it, and a value that is not the default. Each of them has to change the connection.</summary>
    private static readonly IReadOnlyDictionary<string, (string Before, string Value)> Counts = new Dictionary<string, (string, string)>
    {
        ["coverage.mode"] = ("", "computer"),
        ["apps.rules"] = ("coverage.mode=apps", "tor name:firefox.exe"),
        ["sites.rules"] = ("", "direct domain:example.org"),
        ["sites.myCountryDirect"] = ("bridges.country=DE", "on"),
        ["coverage.homeNetwork"] = ("", "off"),
        ["protection.block"] = ("coverage.mode=computer", "off"),
        ["bridges.use"] = ("", "own"),
        ["bridges.tryFirst"] = ("", "snowflake"),
        ["bridges.fronts"] = ("", "on front.example.org"),
        ["bridges.country"] = ("", "IR"),
        ["bridges.ampCache"] = ("", "on"),
        ["route.exitCountry"] = ("", "CH"),
        ["route.entryCountry"] = ("", "NL"),
        ["route.entryRelay"] = ("", Relay),
        ["route.exitRelay"] = ("", Relay),
        ["route.exitMayChange"] = ("", "on"),
        ["connect.timeout"] = ("", "0"),
        ["connect.allowedPorts"] = ("", "443"),
        ["proxy.scope"] = ("", "local"),
        ["proxy.socksPort"] = ("", "9150"),
        ["proxy.httpPort"] = ("", "8118"),
        ["sharing.lan"] = ("", "on"),
        ["sharing.interface"] = ("sharing.lan=on", "wlan0"),
        ["upstreamProxy.type"] = ("upstreamProxy.address=proxy.example:1080", "socks5"),
        ["upstreamProxy.address"] = ("upstreamProxy.address=other.example:1080;upstreamProxy.type=socks5", "proxy.example:1080"),
        ["upstreamProxy.login"] = ("upstreamProxy.address=proxy.example:1080;upstreamProxy.type=socks5", "jane:swordfish"),
        ["tunnel.stack"] = ("", "mixed"),
        ["tunnel.mtu"] = ("", "1400"),
        ["tunnel.ipv6"] = ("", "off"),
        ["names.ownEndings"] = ("", "corp.example"),
        ["tor.engine"] = ("", "artihop"),
        ["tor.ipv6"] = ("", "off"),
        ["tor.padding"] = ("", "on"),
        ["tor.circuitMinutes"] = ("", "30"),
    };

    /// <summary>The app does these itself, before or after a connection or without one.</summary>
    private static readonly ImmutableArray<string> NotAboutTheConnection =
    [
        "start.connect", "start.withComputer", "window.closeToTray", "window.systemTitleBar", "look.language", "look.theme", "look.textSize", "look.reduceMotion",
        "notifications.show", "privacy.clearOnDisconnect", "privacy.clearClipboard", "updates.notify", "updates.channel", "volunteer.autoStart", "volunteer.capacity",
    ];

    private static readonly ImmutableArray<NetworkCard> Cards =
    [
        new("eth0", "", NetworkInterfaceType.Ethernet, IsUp: true, HasGateway: true, [IPAddress.Parse("192.0.2.10")]),
        new("wlan0", "", NetworkInterfaceType.Wireless80211, IsUp: true, HasGateway: false, [IPAddress.Parse("192.168.4.1")]),
    ];

    [Fact]
    public void Every_setting_changes_the_connection_or_is_named_as_one_that_does_not()
    {
        Assert.Equal(SettingsRegistry.All.Select(setting => setting.Key).Order(), Counts.Keys.Concat(NotAboutTheConnection).Order());
        Assert.All(Counts, row =>
        {
            var before = With(row.Value.Before);
            Assert.NotEqual(Words(Settle(before).Request), Words(Settle(before.WithText(SettingsRegistry.Find(row.Key)!, row.Value.Value)!).Request));
        });
    }

    [Theory]
    [InlineData("", "Browser { SocksOnly = False }")]
    [InlineData("proxy.scope=socks", "Browser { SocksOnly = True }")]
    [InlineData("proxy.scope=local", "PortOnly { }")]
    [InlineData("coverage.mode=computer;proxy.scope=local", "WholeComputer")]
    [InlineData("coverage.mode=apps", "SomeApps")]
    public void The_coverage_is_what_was_chosen(string settings, string expected) =>
        Assert.StartsWith(expected, Settle(With(settings)).Request.Coverage.ToString(), StringComparison.Ordinal);

    /// <summary>The setting is on for everybody. "Only my browser" needs no rights, so it can block nothing (#84).</summary>
    [Theory]
    [InlineData("", SystemKind.Windows, false)]
    [InlineData("proxy.scope=local", SystemKind.Linux, false)]
    [InlineData("coverage.mode=apps", SystemKind.Windows, true)]
    [InlineData("coverage.mode=apps", SystemKind.Linux, false)] // Linux cannot tell from which program a connection comes when it blocks.
    [InlineData("coverage.mode=computer", SystemKind.Windows, true)]
    [InlineData("coverage.mode=computer", SystemKind.Linux, true)]
    public void Blocking_only_counts_with_a_tunnel_84(string settings, SystemKind system, bool blocks) =>
        Assert.Equal(blocks, RequestFrom.Settings(With(settings), OwnBridges.Empty, () => Cards, system).Request.Block);

    [Theory]
    [InlineData("", BridgePolicy.Automatic, null)]
    [InlineData("bridges.tryFirst=obfs4", BridgePolicy.FirstKind, Transport.Obfs4)]
    [InlineData("bridges.use=always", BridgePolicy.Always, null)]
    [InlineData("bridges.use=never;bridges.tryFirst=obfs4", BridgePolicy.Never, null)]
    [InlineData("bridges.use=obfs4", BridgePolicy.OnlyKind, Transport.Obfs4)]
    [InlineData("bridges.use=webtunnel", BridgePolicy.OnlyKind, Transport.WebTunnel)]
    [InlineData("bridges.use=snowflake", BridgePolicy.OnlyKind, Transport.Snowflake)]
    [InlineData("bridges.use=meek", BridgePolicy.OnlyKind, Transport.Meek)]
    [InlineData("bridges.use=plain", BridgePolicy.OnlyKind, Transport.Plain)]
    [InlineData("bridges.use=own", BridgePolicy.Own, null)]
    public void Every_choice_of_bridges_has_its_policy(string settings, BridgePolicy policy, Transport? kind)
    {
        var bridges = Settle(With(settings)).Request.Bridges;
        Assert.Equal((policy, kind), (bridges.Policy, bridges.Kind));
    }

    /// <summary>With an empty list the connect has to fail, and never go on with other bridges or without one.</summary>
    [Fact]
    public void Own_bridges_are_used_alone_and_stay_chosen_without_a_usable_one_70()
    {
        var own = OwnBridges.Empty.Add([new OwnBridge(Sample.Obfs4(1)), new OwnBridge(Sample.Obfs4(2), IsOn: false), new OwnBridge("nonsense")]);
        Assert.Equal(["Obfs4 bridge"], Settle(With("bridges.use=own"), own).Request.Bridges.Own.Select(line => line.ToString()));
        Assert.Empty(Settle(With("bridges.use=always"), own).Request.Bridges.Own);
        Assert.Equal((BridgePolicy.Own, 0), Settle(With("bridges.use=own")).Request.Bridges is var none ? (none.Policy, none.Own.Length) : default);
    }

    [Theory]
    // With bridges alone Tor cannot use it, so it does not even go into the request.
    [InlineData("bridges.use=always;route.entryCountry=NL", "route.entryCountry BridgeIsFirstRelay", false)]
    [InlineData("bridges.use=obfs4;route.entryCountry=NL", "route.entryCountry BridgeIsFirstRelay", false)]
    [InlineData("bridges.use=own;route.entryCountry=NL", "route.entryCountry BridgeIsFirstRelay", false)]
    [InlineData("route.entryCountry=NL", "route.entryCountry BridgeIsFirstRelay", true)]
    [InlineData("bridges.tryFirst=obfs4;route.entryCountry=NL", "route.entryCountry BridgeIsFirstRelay", true)]
    [InlineData("bridges.use=never;route.entryCountry=NL", "", true)]
    public void A_first_relay_that_does_not_count_with_bridges_is_said(string settings, string unused, bool stays)
    {
        var settled = Settle(With(settings));
        Assert.Equal(unused, Said(settled));
        Assert.Equal(stays ? new RelayPin.Country("NL") : null, settled.Request.Route.First);
    }

    [Theory]
    [InlineData("route.exitCountry=DE;route.exitRelay=" + Relay, "route.exitCountry RelayIsChosen")]
    [InlineData("bridges.use=never;route.entryCountry=DE;route.entryRelay=" + Relay, "route.entryCountry RelayIsChosen")]
    [InlineData("bridges.use=always;route.entryCountry=DE;route.entryRelay=" + Relay, "route.entryCountry RelayIsChosen, route.entryRelay BridgeIsFirstRelay")]
    [InlineData("bridges.use=obfs4;bridges.tryFirst=meek", "bridges.tryFirst WayIsChosen")]
    [InlineData("bridges.use=obfs4;bridges.ampCache=on;bridges.fronts=a.example", "bridges.ampCache NotForTheseBridges, bridges.fronts NotForTheseBridges")]
    [InlineData("bridges.use=own;bridges.ampCache=on", "bridges.ampCache NotForTheseBridges")]
    [InlineData("bridges.use=meek;bridges.fronts=a.example", "")]
    [InlineData("bridges.ampCache=on;bridges.fronts=a.example", "bridges.fronts AmpCacheHasItsFront")]
    [InlineData("bridges.use=snowflake;bridges.fronts=off a.example;bridges.ampCache=on", "")]
    [InlineData("upstreamProxy.type=https;upstreamProxy.address=p.example:80", "upstreamProxy.type NoSnowflakeThroughHttpsProxy")]
    [InlineData("upstreamProxy.type=https;upstreamProxy.address=p.example:80;bridges.use=obfs4", "")]
    [InlineData("upstreamProxy.type=https;upstreamProxy.address=p.example:80;bridges.use=never", "")]
    [InlineData("upstreamProxy.type=socks5;upstreamProxy.address=p.example:80", "")]
    [InlineData("tor.engine=artihop;tor.ipv6=on", "tor.ipv6 ArtiHopDecides")]
    [InlineData("coverage.mode=computer;sites.myCountryDirect=on", "sites.myCountryDirect CountryIsMissing")]
    [InlineData("coverage.mode=apps;sites.myCountryDirect=on;bridges.country=DE;sites.rules=direct domain:example.org", "")]
    [InlineData("sites.myCountryDirect=on;sites.rules=blocked domain:example.org", "sites.rules NeedsTunnel, sites.myCountryDirect NeedsTunnel")]
    // Below a switch that is off, nobody expects anything.
    [InlineData("bridges.use=never;bridges.tryFirst=meek;bridges.ampCache=on;bridges.fronts=a.example", "")]
    [InlineData("sharing.interface=eth7;upstreamProxy.address=p.example:80;upstreamProxy.login=jane:x", "")]
    public void A_choice_that_does_not_count_is_said(string settings, string unused) => Assert.Equal(unused, Said(Settle(With(settings))));

    [Theory]
    [InlineData("upstreamProxy.type=https;upstreamProxy.address=p.example:80;bridges.use=snowflake", ReasonCode.UpstreamProxyFailed)]
    [InlineData("upstreamProxy.type=socks5", ReasonCode.UpstreamProxyFailed)]
    [InlineData("sharing.lan=on;sharing.interface=eth7", ReasonCode.ShareAddressGone)]
    public void What_cannot_work_ends_before_anything_is_started(string settings, ReasonCode code) =>
        Assert.Equal(code, Assert.Throws<ReasonException>(() => Settle(With(settings))).Reason.Code);

    [Fact]
    public void Own_snowflake_bridges_are_left_out_behind_an_HTTPS_proxy_and_that_is_said()
    {
        var settings = With("upstreamProxy.type=https;upstreamProxy.address=p.example:80;bridges.use=own");
        var both = Settle(settings, OwnBridges.Empty.Add([new OwnBridge(Sample.Snowflake()), new OwnBridge(Sample.Obfs4())]));
        Assert.Equal([Transport.Obfs4], both.Request.Bridges.Own.Select(line => line.Transport));
        Assert.Equal("upstreamProxy.type NoSnowflakeThroughHttpsProxy", Said(both));
        Assert.Throws<ReasonException>(() => Settle(settings, OwnBridges.Empty.Add([new OwnBridge(Sample.Snowflake())])));
    }

    [Fact]
    public void Own_lines_are_used_as_they_are_and_that_is_said_too() => Assert.Equal(
        "bridges.ampCache NotForTheseBridges, bridges.fronts NotForTheseBridges",
        Said(Settle(With("bridges.use=own;bridges.ampCache=on;bridges.fronts=a.example"), OwnBridges.Empty.Add([new OwnBridge(Sample.Snowflake())]))));

    [Fact]
    public void The_proxy_gets_its_login()
    {
        var proxy = Settle(With("upstreamProxy.type=https;upstreamProxy.address=[2001:db8::1]:8080;upstreamProxy.login=jane:sword:fish;bridges.use=never")).Request.UpstreamProxy;
        Assert.Equal(new UpstreamProxy(UpstreamProxyKind.Https, "2001:db8::1", 8080, "jane", "sword:fish"), proxy);
    }

    /// <summary>A router has one address on each side, and only the chosen one is opened (#89).</summary>
    [Theory]
    [InlineData("sharing.lan=on", null)]
    [InlineData("sharing.lan=on;sharing.interface=wlan0", "192.168.4.1")]
    [InlineData("sharing.lan=on;sharing.interface=192.0.2.10", "192.0.2.10")]
    public void Tor_is_shared_on_the_chosen_address_89(string settings, string? address) =>
        Assert.Equal(new LanShare(address is null ? null : IPAddress.Parse(address)), Settle(With(settings)).Request.Share);

    [Fact]
    public void The_network_is_only_asked_if_one_adapter_is_chosen() =>
        Assert.Null(RequestFrom.Settings(With("sharing.interface=wlan0"), OwnBridges.Empty, () => throw new InvalidOperationException()).Request.Share);

    [Fact]
    public void No_time_limit_is_a_limit_that_every_timer_takes()
    {
        Assert.Null(Settle(With("")).Request.Expert.TimePerTry);
        Assert.Equal(TimeSpan.FromSeconds(45), Settle(With("connect.timeout=45")).Request.Expert.TimePerTry);
        var none = Settle(With("connect.timeout=0")).Request.Expert.TimePerTry!.Value;
        Assert.True(none > TimeSpan.FromDays(30));
        using var timer = new CancellationTokenSource(none, TimeProvider.System);
    }

    [Theory]
    [InlineData("", "Domain example.org Direct, Country de Direct")]
    [InlineData("\nblocked country:de", "Domain example.org Direct, Country de Blocked")]
    public void Sites_of_my_country_go_direct_unless_a_rule_says_something_else(string more, string expected)
    {
        var settings = With("sites.myCountryDirect=on;bridges.country=DE").WithText(SettingsRegistry.Sites, "direct domain:example.org" + more)!;
        Assert.Equal(expected, string.Join(", ", Settle(settings).Request.Sites.Select(site => $"{site.Kind} {site.Value} {site.Path}")));
    }

    /// <summary>The tunnel would not start with one rule more. Without this one the sites only go through Tor.</summary>
    [Fact]
    public void My_country_is_left_out_when_there_is_no_room_for_it_and_that_is_said()
    {
        var settings = With("coverage.mode=computer;sites.myCountryDirect=on;bridges.country=DE")
            .WithText(SettingsRegistry.Sites, string.Join('\n', Enumerable.Range(1, PlanCheck.MaxEntries).Select(number => $"direct domain:site{number}.example")))!;
        Assert.Equal(PlanCheck.MaxEntries, Settle(settings).Request.Sites.Length);
        Assert.Equal("sites.myCountryDirect TooManyRules", Said(Settle(settings)));
    }

    /// <summary>A rule that does nothing must not look as if it did. Whether a list is missing says the tunnel.</summary>
    [Theory]
    [InlineData("coverage.mode=apps", "blocked category:category-ads-all", "")]
    [InlineData("coverage.mode=computer", "direct domain:example.org\nblocked range:192.0.2.0/24", "")]
    [InlineData("", "direct country:de", "sites.rules NeedsTunnel")]
    public void Rules_for_websites_need_a_tunnel_and_that_is_said(string settings, string sites, string said) =>
        Assert.Equal(said, Said(Settle(With(settings).WithText(SettingsRegistry.Sites, sites)!)));

    [Fact]
    public void Pasted_fronts_can_be_web_addresses() =>
        Assert.Equal([new OwnFront("a.example", true), new OwnFront("b.example.org", true)], OwnFront.Read("https://a.example/x, b.example.org nonsense"));

    /// <summary>Such as "bridges.use=own;sharing.lan=on".</summary>
    private static AppSettings With(string settings) => settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=', 2))
        .Aggregate(AppSettings.New(SystemKind.Linux), (all, pair) => all.WithText(SettingsRegistry.Find(pair[0])!, pair[1]) ?? throw new ArgumentException(pair[0]));

    private static SettledRequest Settle(AppSettings settings, OwnBridges? own = null) => RequestFrom.Settings(settings, own ?? OwnBridges.Empty, () => Cards);

    private static string Said(SettledRequest settled) => string.Join(", ", settled.Unused.Select(unused => $"{unused.Setting.Key} {unused.Why}"));

    /// <summary>Everything in it. Records do not compare what is in their lists.</summary>
    private static string Words(ConnectionRequest request)
    {
        var apps = request.Coverage switch
        {
            Coverage.SomeApps some => some.Apps,
            Coverage.WholeComputer whole => whole.Apps,
            _ => [],
        };
        var (proxy, tor) = (request.UpstreamProxy, request.Expert.Tor);
        return string.Join('\n',
        [
            $"{request.Coverage.GetType().Name} {(request.Coverage as Coverage.Browser)?.SocksOnly}", .. apps.Select(app => $"{app}"),
            $"{request.Bridges.Policy} {request.Bridges.Kind} {request.Bridges.ViaAmpCache} {request.Bridges.Country}", .. request.Bridges.Own.Select(line => line.Raw), .. request.Bridges.Fronts,
            $"{request.Route} {request.Engine} {request.Block} {request.Share} {request.AllowHomeNetwork}", $"{proxy?.Kind} {proxy?.Host} {proxy?.Port} {proxy?.User} {proxy?.Password}",
            .. request.Sites.Select(site => $"{site}"), $"{request.Expert.SocksPort} {request.Expert.HttpPort} {request.Expert.TimePerTry} {request.Expert.Tunnel}", .. request.Expert.OwnEndings,
            $"{tor.Ipv6} {tor.Padding} {tor.CircuitMinutes}", .. tor.AllowedPorts.Select(port => $"{port}"),
        ]);
    }
}
