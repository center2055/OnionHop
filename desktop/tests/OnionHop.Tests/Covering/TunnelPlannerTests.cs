using System.Collections.Immutable;
using System.Globalization;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.Guards;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Covering;

/// <summary>What the user wants, and where a program then really comes out: the plan goes through the rules of the tunnel program.</summary>
public sealed class TunnelPlannerTests
{
    private const string TorProgram = @"C:\Users\Jane Doe\AppData\Local\OnionHop\tor\tor.exe", OwnProgram = @"C:\Program Files\OnionHop\OnionHop.exe";
    private const string Mail = @"C:\Program Files\Mail\mail.exe", Game = @"D:\Games\Shooter\bin\game.exe", Spy = @"C:\Tools\spy.exe", Other = @"C:\Windows\System32\curl.exe";

    private static readonly PlanFacts Facts = new([TorProgram, OwnProgram], app => $"login{app.Value.Length}", new TunnelCheck("check.example", 443, "c4D5"), FakeAddressEpoch: 3, _ => null);

    private static readonly Outside World = new(
        new Dictionary<string, string>
        {
            ["site.example"] = "192.0.2.7", ["bank.example"] = "192.0.2.20", ["www.bank.example"] = "192.0.2.21", ["ads.example"] = "192.0.2.31",
            ["proxy.example"] = "192.0.2.50", ["printer"] = "192.168.1.9", ["printer.fritz.box"] = "192.168.1.9", ["nas.corp.example"] = "192.168.1.8",
            ["front.example"] = "192.0.2.10", ["check.example"] = "198.51.100.40",
        },
        new Dictionary<string, string[]>());

    private static readonly ImmutableArray<AppRule> Apps =
    [
        new(new AppMatcher(MatchKind.ExactPath, Mail), TrafficPath.Tor),
        new(new AppMatcher(MatchKind.AppFolder, @"D:\Games\Shooter"), TrafficPath.Direct),
        new(new AppMatcher(MatchKind.Name, "spy.exe"), TrafficPath.Blocked),
    ];

    private static readonly ImmutableArray<SiteRule> Sites =
    [
        new(SiteKind.Domain, "bank.example", TrafficPath.Direct),
        new(SiteKind.Domain, "ads.example", TrafficPath.Blocked),
        new(SiteKind.AddressRange, "203.0.113.0/25", TrafficPath.Direct),
        new(SiteKind.AddressRange, "203.0.113.128/25", TrafficPath.Blocked),
        new(SiteKind.Country, "de", TrafficPath.Direct),
        new(SiteKind.Category, "category-ads-all", TrafficPath.Blocked),
    ];

    /// <summary>One row for each kind of rule: program, target, protocol and port, then the way with "whole computer" and with "some apps".</summary>
    private const string Table =
        """
        # The programs of OnionHop reach the network by themselves, but UDP only for Snowflake.
        tor   | 192.0.2.10        | tcp 443  | direct         | direct
        tor   | 192.0.2.10        | udp 443  | refused        | direct
        tor   | front.example     | tcp 443  | direct         | direct
        own   | site.example      | tcp 443  | direct         | direct
        own   | 192.0.2.10        | tcp 443  | direct         | direct
        # Only the check of OnionHop goes in.
        own   | check.example     | tcp 443  | Tor, login c4D5 | Tor, login c4D5
        # Programs: a path, a folder and a name.
        mail  | site.example      | tcp 443  | Tor, login login30 | Tor, login login30
        mail  | 192.0.2.7         | tcp 443  | Tor, login login30 | Tor, login login30
        mail  | 192.0.2.7         | udp 443  | refused        | refused
        game  | site.example      | tcp 443  | direct         | direct
        game  | 192.0.2.7         | udp 3478 | direct         | direct
        spy   | site.example      | tcp 443  | refused        | refused
        spy   | 192.0.2.7         | udp 443  | refused        | refused
        other | site.example      | tcp 443  | Tor            | direct
        other | 192.0.2.7         | tcp 443  | Tor            | direct
        other | 192.0.2.7         | udp 443  | refused        | direct
        # A site counts for the programs in Tor and for the others.
        mail  | www.bank.example  | tcp 443  | direct         | direct
        other | bank.example      | tcp 443  | direct         | direct
        mail  | ads.example       | tcp 443  | refused        | refused
        other | ads.example       | tcp 443  | refused        | refused
        other | 203.0.113.9       | tcp 443  | direct         | direct
        other | 203.0.113.200     | tcp 443  | refused        | refused
        # What Tor itself needs.
        other | 192.0.2.50        | tcp 1080 | direct         | direct
        # At home.
        other | printer.fritz.box | tcp 631  | direct         | direct
        other | nas.corp.example  | tcp 445  | direct         | direct
        mail  | 192.168.1.9       | tcp 631  | direct         | direct
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_kind_of_rule_does_what_it_says_in_each_mode(bool isWhole)
    {
        var plan = Plan(Request(isWhole) with { UpstreamProxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "192.0.2.50", 1080, null, null) }, ["fritz.box"], "front.example");
        var walk = Walk(plan);
        var rows = Table.Split('\n').Where(line => !line.StartsWith('#')).Select(line => line.Split('|').Select(cell => cell.Trim()).ToArray()).ToList();

        Assert.True(rows.Count > 20);
        Found.Nothing(rows.Select(row =>
        {
            var way = row[2].Split(' ');
            var goes = walk.Connect(Path(row[0]), row[1], way[0], int.Parse(way[1], CultureInfo.InvariantCulture));
            var expected = row[isWhole ? 3 : 4];
            return goes == expected ? null : $"{row[0]} to {row[1]}, {row[2]}: expected {expected}, but {goes}";
        }).OfType<string>());
    }

    /// <summary>Closed, neither the devices are reached nor does the router hear any name.</summary>
    [Fact]
    public void A_closed_home_network_is_closed_and_its_names_stay_inside()
    {
        var plan = Plan(Request(isWhole: true) with { AllowHomeNetwork = false }, ["fritz.box"]);
        Assert.Empty(plan.Names.HomeSuffixes);
        Assert.Equal("refused", Walk(plan).Connect(Other, "192.168.1.9", "tcp", 631));
        Assert.Equal(["corp.example", "fritz.box"], Plan(Request(isWhole: true), ["fritz.box"]).Names.HomeSuffixes);
    }

    /// <summary>With more than the helper takes there would be no tunnel at all. What does not fit any more is left out (#68).</summary>
    [Fact]
    public void Lists_stand_in_the_plan_as_far_as_there_is_room_and_a_missing_one_stops_nothing_68()
    {
        ImmutableArray<SiteRule> rules = [new(SiteKind.Domain, "bank.example", TrafficPath.Direct), .. Enumerable.Range(0, 10).Select(number => new SiteRule(SiteKind.Category, $"kind-{number}", TrafficPath.Blocked))];
        var needs = new TunnelNeeds(Request(isWhole: true) with { Sites = rules }, new EngineFolders("engines"), [], false, []);
        var plan = TunnelPlanner.Plan(needs, Facts with { ListOf = rule => rule.Value is "bank.example" or "kind-1" ? null : new SiteList(SiteList.NameFor(rule.Kind, rule.Value)!, new byte[SiteList.MaxBytes]) });

        Assert.Equal(
            ["geosite-kind-0", "geosite-kind-2", "geosite-kind-3", "geosite-kind-4", "geosite-kind-5", "geosite-kind-6", "geosite-kind-7", "geosite-kind-8"],
            plan.Sites.SelectMany(site => site.Lists).Select(list => list.Name));
        Assert.Equal(rules.Length, plan.Sites.Length);
    }

    /// <summary>Snowflake is made of UDP. Without it no packet of an engine may go out: a stranger's can be taken for one (E1).</summary>
    [Theory]
    [InlineData(true, "direct")]
    [InlineData(false, "refused")]
    public void Engines_get_udp_only_for_snowflake(bool withSnowflake, string expected)
    {
        var needs = new TunnelNeeds(Request(isWhole: true), new EngineFolders("engines"), [], withSnowflake, []);
        Assert.Equal(expected, Walk(TunnelPlanner.Plan(needs, Facts)).Connect(TorProgram, "192.0.2.10", "udp", 3478));
    }

    /// <summary>Tor asks the system for it, and with a made-up address it would never get there.</summary>
    [Fact]
    public void The_name_of_a_proxy_in_front_of_Tor_gets_its_real_address()
    {
        var plan = Plan(Request(isWhole: true) with { UpstreamProxy = new UpstreamProxy(UpstreamProxyKind.Https, "proxy.example", 3128, null, null) }, [], "front.example");
        Assert.Equal(["proxy.example", "front.example"], plan.Names.EngineNames);
        Assert.Empty(plan.AlwaysDirect);
        Assert.Equal("direct", Walk(plan).Connect(TorProgram, "proxy.example", "tcp", 3128));
    }

    [Fact]
    public void Each_program_in_Tor_has_a_login_and_no_other_has_one()
    {
        var plan = Plan(Request(isWhole: false), []);
        Assert.Equal(["login30", null, null], plan.Apps.Select(app => app.RouteToken));
        Assert.Equal((TrafficPath.Direct, 9050), (plan.Default, plan.TorSocks.Port));
        Assert.Equal((TrafficPath.Tor, 9150), Plan(Request(isWhole: true) with { Expert = ConnectionBench.Request.Expert with { SocksPort = 9150 } }, []) is var other ? (other.Default, other.TorSocks.Port) : default);
    }

    [Fact]
    public void A_plan_outside_the_limits_is_a_reason_and_never_sent()
    {
        var request = ConnectionBench.Whole with { Expert = ConnectionBench.Request.Expert with { Tunnel = new TunnelOptions(null, PacketSize: 10, Ipv6: true) } };
        var error = Assert.Throws<ReasonException>(() => Plan(request, []));
        Assert.Equal(new Reason(ReasonCode.TunnelStartFailed, "The plan is refused: PacketSize"), error.Reason);
    }

    /// <summary>Whoever has asked for the block must not find out later that there is none. Without that wish nothing is missing.</summary>
    [Fact]
    public void A_Linux_without_a_firewall_program_is_told_before_the_connect()
    {
        Assert.Equal(ReasonCode.NoFirewallTool, TunnelPlanner.WhyNot(ConnectionBench.Blocked, SystemKind.Linux, canBlock: false)?.Code);
        Assert.Null(TunnelPlanner.WhyNot(ConnectionBench.Whole, SystemKind.Linux, canBlock: false));
    }

    [Theory]
    [InlineData("whole", SystemKind.Windows, null)]
    [InlineData("whole", SystemKind.Linux, null)]
    [InlineData("whole", SystemKind.MacOS, ReasonCode.NotInThisVersion)]
    [InlineData("block", SystemKind.Windows, null)]
    [InlineData("block", SystemKind.Linux, null)]
    [InlineData("block", SystemKind.MacOS, ReasonCode.NotInThisVersion)]
    [InlineData("many rules", SystemKind.Windows, ReasonCode.TunnelStartFailed)]
    [InlineData("proxy here", SystemKind.Windows, ReasonCode.UpstreamProxyInsideTunnel)] // (#80)
    [InlineData("proxy by name", SystemKind.Windows, ReasonCode.UpstreamProxyInsideTunnel)]
    [InlineData("proxy here and direct", SystemKind.Windows, null)]
    [InlineData("proxy here, some apps", SystemKind.Windows, null)]
    [InlineData("proxy elsewhere", SystemKind.Windows, null)]
    public void What_cannot_work_is_known_before_anything_starts(string what, SystemKind system, ReasonCode? expected)
    {
        var whole = ConnectionBench.Whole;
        var request = what switch
        {
            "block" => ConnectionBench.Blocked,
            "many rules" => whole with { Sites = [.. Enumerable.Range(1, PlanCheck.MaxEntries + 1).Select(number => new SiteRule(SiteKind.Domain, $"a{number}.example", TrafficPath.Direct))] },
            "proxy here" => whole with { UpstreamProxy = At("127.0.0.1") },
            "proxy by name" => whole with { UpstreamProxy = At("localhost") },
            "proxy here and direct" => whole with { Coverage = new Coverage.WholeComputer(Apps), UpstreamProxy = At("127.0.0.1") },
            "proxy here, some apps" => whole with { Coverage = new Coverage.SomeApps([]), UpstreamProxy = At("127.0.0.1") },
            "proxy elsewhere" => whole with { UpstreamProxy = At("192.0.2.50") },
            _ => whole,
        };
        Assert.Equal(expected, TunnelPlanner.WhyNot(request, system, canBlock: true)?.Code);

        static UpstreamProxy At(string host) => new(UpstreamProxyKind.Socks5, host, 1080, null, null);
    }

    private static ConnectionRequest Request(bool isWhole) => ConnectionBench.Request with
    {
        Coverage = isWhole ? new Coverage.WholeComputer(Apps) : new Coverage.SomeApps(Apps),
        Sites = Sites,
        Expert = ConnectionBench.Request.Expert with { OwnEndings = ["corp.example"] },
        AllowHomeNetwork = true,
    };

    private static RoutingPlan Plan(ConnectionRequest request, ImmutableArray<string> fromRouter, params ImmutableArray<string> engineNames) =>
        TunnelPlanner.Plan(new TunnelNeeds(request, new EngineFolders("engines"), engineNames, WithSnowflake: false, fromRouter), Facts);

    private static RuleWalk Walk(RoutingPlan plan) => new(SingBoxConfig.Build(plan, TunnelCases.Environment(TunnelSystem.Windows)), World);

    private static string Path(string program) => program switch
    {
        "tor" => TorProgram,
        "own" => OwnProgram,
        "mail" => Mail,
        "game" => Game,
        "spy" => Spy,
        _ => Other,
    };
}
