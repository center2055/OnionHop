using System.Globalization;
using System.Net;
using OnionHop.Tests.Guards;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Tunnel;

/// <summary>
/// Where everything goes, as tables. The order of the rules is the meaning, so these walk through them for each kind of
/// program and target. [L] and [W] stand behind what was also measured with the real program, on Linux and on Windows,
/// before this code was written. The rest follows from the rules alone.
/// </summary>
public sealed class RuleOrderTests
{
    // "nobody" is a program that has closed its socket already. .9 at home is a printer, .1 the router.
    private const string Connections = """
        program | target                  | way      | whole computer        | only some apps
        tor     | 192.0.2.1               | tcp 443  | direct [LW]           | direct
        tor     | 192.0.2.1               | tcp 53   | direct [LW]           | direct [L]
        tor     | 192.168.1.9             | tcp 9001 | direct                | direct
        bridge  | tracker.example         | tcp 443  | direct [L]            | direct
        tor     | 192.0.2.1               | icmp     | refused               | direct
        bridge  | front.example           | tcp 443  | direct [LW]           | direct
        bridge  | 192.0.2.1               | udp 3478 | direct [L]            | direct
        bridge  | 192.0.2.1               | udp 443  | refused [L]           | direct
        bridge  | 192.0.2.8               | udp 53   | tunnel answers [LW]   | tunnel answers [L]
        mail    | site.example            | tcp 443  | Tor, login a1B2 [LW]  | Tor, login a1B2 [LW]
        mail    | site.example            | udp 443  | refused [LW]          | refused [LW]
        mail    | 192.0.2.1               | tcp 443  | Tor, login a1B2 [LW]  | Tor, login a1B2 [L]
        mail    | 192.0.2.1               | udp 443  | refused               | refused
        mail    | 192.0.2.1               | icmp     | refused [L]           | refused
        mail    | 2001:db8::1             | tcp 443  | Tor, login a1B2 [L]   | Tor, login a1B2
        mail    | 192.0.2.1               | tcp 853  | Tor, login a1B2       | Tor, login a1B2
        notes   | site.example            | tcp 443  | Tor                   | Tor
        notes   | 192.0.2.1               | udp 443  | refused               | refused
        chat    | site.example            | tcp 443  | direct [LW]           | direct [L]
        chat    | site.example            | udp 443  | direct [LW]           | direct
        chat    | 2001:db8::1             | tcp 443  | direct [L]            | direct
        game    | site.example            | tcp 443  | refused [LW]          | refused [LW]
        game    | 192.0.2.1               | tcp 443  | refused [W]           | refused
        game    | 192.0.2.1               | udp 443  | refused               | refused
        other   | site.example            | tcp 443  | Tor [LW]              | direct [LW]
        other   | site.example            | udp 443  | refused [LW]          | direct [LW]
        other   | 192.0.2.1               | tcp 443  | Tor                   | direct
        other   | 192.0.2.1               | icmp     | refused               | direct [W]
        nobody  | 192.0.2.1               | tcp 443  | Tor                   | direct
        nobody  | 192.0.2.1               | udp 443  | refused               | refused [LW]

        mail    | 192.0.2.8               | tcp 53   | tunnel answers [LW]   | tunnel answers
        mail    | 192.0.2.8               | udp 53   | tunnel answers [L]    | tunnel answers
        chat    | 192.0.2.8               | udp 53   | tunnel answers        | tunnel answers
        game    | 192.0.2.8               | udp 53   | tunnel answers        | tunnel answers
        other   | 192.168.1.1             | udp 53   | tunnel answers        | tunnel answers
        mail    | 192.168.1.1             | tcp 53   | tunnel answers [L]    | tunnel answers
        mail    | 192.168.1.1             | tcp 853  | refused               | refused
        chat    | 192.168.1.1             | udp 853  | refused               | refused
        mail    | 198.19.255.2            | udp 53   | tunnel answers [LW]   | tunnel answers [L]
        mail    | 198.19.255.77           | tcp 443  | refused [LW]          | refused [L]
        chat    | 198.18.200.1            | tcp 443  | refused               | refused
        mail    | 198.18.200.1            | tcp 443  | refused [LW]          | refused [L]
        mail    | fd6f:6e69:6f6e:5::1     | tcp 443  | refused [LW]          | refused [L]

        mail    | printer.lan             | tcp 631  | direct [L]            | direct
        mail    | 192.168.1.9             | tcp 631  | direct [L]            | direct
        mail    | 192.168.1.9             | udp 161  | direct                | direct
        other   | 192.168.1.9             | tcp 631  | direct                | direct
        game    | 192.168.1.9             | tcp 631  | refused [L]           | refused

        mail    | abc.onion               | tcp 80   | Tor, login a1B2 [LW]  | Tor, login a1B2
        notes   | abc.onion               | tcp 80   | Tor                   | Tor
        chat    | abc.onion               | tcp 80   | Tor [L]               | Tor
        other   | abc.onion               | tcp 80   | Tor [L]               | Tor [LW]
        game    | abc.onion               | tcp 80   | refused               | refused
        mail    | abc.onion               | udp 443  | refused               | refused
        chat    | abc.onion               | udp 443  | refused               | refused
        other   | abc.onion               | icmp     | refused               | refused

        mail    | tracker.example         | tcp 443  | refused [L]           | refused
        chat    | tracker.example         | tcp 443  | refused [L]           | refused
        chat    | a.tracker.example       | udp 443  | refused               | refused
        mail    | ads.example             | tcp 443  | refused [LW]          | refused
        chat    | ads.example             | tcp 443  | refused [W]           | refused
        other   | ads.example             | tcp 443  | refused               | refused [LW]
        mail    | bank.example            | tcp 443  | direct [LW]           | direct
        other   | bank.example            | tcp 443  | direct                | direct
        game    | bank.example            | tcp 443  | refused               | refused
        mail    | ads.bank.example        | tcp 443  | refused [LW]          | refused
        mail    | country.example         | tcp 443  | direct [LW]           | direct [LW]
        chat    | country.example         | tcp 443  | direct [LW]           | direct
        mail    | country.example         | udp 443  | direct [L]            | direct
        mail    | badcountry.example      | tcp 443  | refused [L]           | refused
        chat    | badcountry.example      | udp 443  | refused [L]           | refused
        other   | badcountry.example      | tcp 443  | refused               | refused [L]
        mail    | range.example           | tcp 443  | direct [LW]           | direct
        chat    | badrange.example        | tcp 443  | refused [LW]          | refused
        mail    | 203.0.113.200           | tcp 81   | refused [LW]          | refused [L]
        mail    | 198.51.100.7            | tcp 443  | direct [W]            | direct

        chat    | check.example           | tcp 443  | Tor, login c4D5 [LW]  | Tor, login c4D5 [L]
        tor     | check.example           | tcp 443  | Tor, login c4D5       | Tor, login c4D5
        chat    | check.example           | tcp 80   | direct                | direct
        nobody  | 192.0.2.80              | tcp 3128 | direct                | direct
        mail    | 192.0.2.80              | tcp 3128 | Tor, login a1B2       | Tor, login a1B2
        """;

    private const string Questions = """
        program | name                               | type  | Linux              | Windows
        mail    | site.example                       | A     | fake [L]           | fake [W]
        mail    | site.example                       | AAAA  | empty [L]          | empty [W]
        mail    | site.example                       | HTTPS | empty [L]          | empty [W]
        mail    | site.example                       | TXT   | through-tor [L]    | through-tor [W]
        chat    | site.example                       | TXT   | through-tor [L]    | through-tor
        mail    | site.example                       | MX    | through-tor [L]    | through-tor
        mail    | nothing.example                    | TXT   | through-tor        | empty [W]
        game    | site.example                       | A     | refused [L]        | refused
        game    | site.example                       | TXT   | refused [L]        | refused
        mail    | country.example                    | A     | through-tor [L]    | through-tor [W]
        mail    | range.example                      | A     | through-tor [L]    | through-tor [W]
        mail    | bank.example                       | A     | fake [L]           | fake [W]
        mail    | ads.example                        | AAAA  | fake               | fake [W]
        mail    | printer                            | A     | network [L]        | network [W]
        mail    | printer.lan                        | A     | network [L]        | network [W]
        mail    | printer.corp.example               | A     | network [L]        | network
        mail    | _ipp._tcp.printer.lan              | SRV   | network            | network [W]
        mail    | gone.lan                           | A     | network            | empty [W]
        mail    | a.printer.lan                      | A     | not there          | empty [W]
        mail    | site.example.corp.example          | MX    | not there [L]      | empty
        mail    | site.example.lan                   | TXT   | not there          | empty [W]
        mail    | 9.1.168.192.in-addr.arpa           | PTR   | network [L]        | network [W]
        mail    | 9.0.20.172.in-addr.arpa            | PTR   | network            | network
        mail    | 1.2.0.192.in-addr.arpa             | PTR   | through-tor [L]    | through-tor
        mail    | abc.onion                          | A     | fake [L]           | fake [W]
        mail    | abc.onion                          | TXT   | not there [L]      | empty [W]
        bridge  | front.example                      | A     | network [L]        | network [W]
        game    | front.example                      | A     | network            | network
        mail    | check.example                      | A     | fake [L]           | fake [W]
        """;

    private static readonly Outside World = new(
        new Dictionary<string, string>
        {
            ["site.example"] = "192.0.2.7",
            ["front.example"] = "192.0.2.10",
            ["bank.example"] = "192.0.2.20",
            ["country.example"] = "198.51.100.7",
            ["badcountry.example"] = "198.51.100.200",
            ["range.example"] = "203.0.113.9",
            ["badrange.example"] = "203.0.113.200",
            ["printer"] = "192.168.1.9",
            ["printer.lan"] = "192.168.1.9",
            ["printer.corp.example"] = "192.168.1.9",
            ["_ipp._tcp.printer.lan"] = "192.168.1.9",
            ["9.1.168.192.in-addr.arpa"] = "192.168.1.9",
            ["9.0.20.172.in-addr.arpa"] = "192.168.1.9",
            ["1.2.0.192.in-addr.arpa"] = "192.0.2.1",
        },
        new Dictionary<string, string[]>
        {
            ["geoip-xx"] = ["198.51.100.0/25"],
            ["geoip-yy"] = ["198.51.100.128/25"],
            ["geosite-ads"] = ["ads.example", "ads.bank.example"],
        });

    [Theory]
    [InlineData(TunnelSystem.Windows, TrafficPath.Tor)]
    [InlineData(TunnelSystem.Windows, TrafficPath.Direct)]
    [InlineData(TunnelSystem.Linux, TrafficPath.Tor)]
    [InlineData(TunnelSystem.Linux, TrafficPath.Direct)]
    public void Every_connection_goes_where_the_table_says(TunnelSystem system, TrafficPath rest)
    {
        var walk = Walk(Everything(system, rest), system);

        Found.Nothing(Rows(Connections).Select(row =>
        {
            var way = row[2].Split(' ');
            var goes = Connect(walk, system, row[0], row[1], way[0], way.Length > 1 ? int.Parse(way[1], CultureInfo.InvariantCulture) : 0);
            var expected = rest == TrafficPath.Tor ? row[3] : row[4];
            return goes == expected ? null : $"{row[0]} to {row[1]}, {row[2]}: expected {expected}, but {goes}";
        }).OfType<string>());
    }

    [Theory]
    [InlineData(TunnelSystem.Linux)]
    [InlineData(TunnelSystem.Windows)]
    public void Every_question_is_answered_as_the_table_says(TunnelSystem system)
    {
        var walk = Walk(Everything(system, TrafficPath.Tor), system);

        Found.Nothing(Rows(Questions).Select(row =>
        {
            var answer = walk.Ask(Program(system, row[0]), row[1], row[2]);
            var expected = system == TunnelSystem.Linux ? row[3] : row[4];
            return answer == expected ? null : $"{row[0]} asks for {row[1]} {row[2]}: expected {expected}, but {answer}";
        }).OfType<string>());
    }

    /// <summary>Another order must not stay unseen: each of these rules once stood in a wrong place in a plan or in 3.x.</summary>
    [Theory]
    [InlineData("Tor goes out before questions are taken over", "tor", "192.0.2.1", "tcp", 53, "direct")]
    [InlineData("Blocked programs do not reach the home network", "game", "192.168.1.9", "tcp", 631, "refused")]
    [InlineData("Blocked sites win over direct ones (#55)", "mail", "ads.bank.example", "tcp", 443, "refused")]
    [InlineData("The check goes through Tor although OnionHop itself goes out directly", "tor", "check.example", "tcp", 443, "Tor, login c4D5")]
    public void The_order_that_was_wrong_before_is_right(string why, string program, string target, string protocol, int port, string expected)
    {
        foreach (var system in (TunnelSystem[])[TunnelSystem.Windows, TunnelSystem.Linux])
        {
            Assert.True(expected == Connect(Walk(Everything(system, TrafficPath.Tor), system), system, program, target, protocol, port), $"{why}, {system}");
        }
    }

    [Fact]
    public void A_closed_home_network_is_closed_for_all_but_tor()
    {
        var walk = Walk(Everything(TunnelSystem.Linux, TrafficPath.Direct) with { AllowLocalNetwork = false }, TunnelSystem.Linux);

        Assert.Equal("refused", Connect(walk, TunnelSystem.Linux, "chat", "192.168.1.9", "tcp", 631));
        Assert.Equal("refused", Connect(walk, TunnelSystem.Linux, "other", "printer.lan", "tcp", 631));
        Assert.Equal("direct", Connect(walk, TunnelSystem.Linux, "tor", "192.168.1.9", "tcp", 9001));
    }

    /// <summary>WireGuard sends from the kernel, which has no program. Only Linux tells the kernel from a program that is gone.</summary>
    [Theory]
    [InlineData(TunnelSystem.Linux, TrafficPath.Direct, "direct")]
    [InlineData(TunnelSystem.Windows, TrafficPath.Direct, "refused")]
    [InlineData(TunnelSystem.Linux, TrafficPath.Tor, "refused")]
    public void Packets_of_the_linux_kernel_go_out_when_only_some_apps_use_tor(TunnelSystem system, TrafficPath rest, string expected) =>
        Assert.Equal(expected, Walk(Everything(system, rest), system).Connect(null, "192.0.2.1", "udp", 51820, user: 0));

    /// <summary>The port decides whether the first packet is read, and a program that waits for the other side has none.</summary>
    [Theory]
    [InlineData("tracker.example", 443, "refused")]
    [InlineData("bank.example", 443, "direct")]
    [InlineData("site.example", 443, "Tor, login a1B2")]
    [InlineData("tracker.example", 22, "Tor, login a1B2")]
    public void A_bare_address_is_told_by_the_name_in_the_first_packet(string name, int port, string expected) =>
        Assert.Equal(expected, Walk(Everything(TunnelSystem.Windows, TrafficPath.Tor), TunnelSystem.Windows).Connect(Program(TunnelSystem.Windows, "mail"), "192.0.2.1", "tcp", port, saysName: name));

    [Fact]
    public void Nobody_waits_for_tor_before_it_can_answer()
    {
        var plan = Everything(TunnelSystem.Linux, TrafficPath.Direct);
        var waiting = new RuleWalk(SingBoxConfig.Build(plan, TunnelCases.Environment(TunnelSystem.Linux)), World) { TorReady = false };

        Assert.Equal("fake", waiting.Ask(Program(TunnelSystem.Linux, "chat"), "country.example"));
        Assert.Equal("direct", Connect(waiting, TunnelSystem.Linux, "chat", "country.example", "tcp", 443));
        Assert.Equal("Tor, login a1B2", Connect(waiting, TunnelSystem.Linux, "mail", "country.example", "tcp", 443));
    }

    [Fact]
    public void Without_snowflake_no_program_of_tor_gets_out_with_udp()
    {
        var walk = Walk(Everything(TunnelSystem.Linux, TrafficPath.Tor) with { EngineUdp = false }, TunnelSystem.Linux);

        Assert.Equal("refused", Connect(walk, TunnelSystem.Linux, "bridge", "192.0.2.1", "udp", 3478));
    }

    [Fact]
    public void A_missing_list_takes_only_its_own_rule_away()
    {
        var plan = Everything(TunnelSystem.Linux, TrafficPath.Tor);
        var walk = Walk(plan with { Sites = [.. plan.Sites.Select(site => site with { Lists = [] })] }, TunnelSystem.Linux);

        Assert.Equal("Tor, login a1B2", Connect(walk, TunnelSystem.Linux, "mail", "ads.example", "tcp", 443));
        Assert.Equal("Tor, login a1B2", Connect(walk, TunnelSystem.Linux, "mail", "country.example", "tcp", 443));
        Assert.Equal("refused", Connect(walk, TunnelSystem.Linux, "mail", "tracker.example", "tcp", 443));
        Assert.Equal("direct", Connect(walk, TunnelSystem.Linux, "mail", "range.example", "tcp", 443));
    }

    private static RuleWalk Walk(RoutingPlan plan, TunnelSystem system)
    {
        Assert.Null(PlanCheck.Check(plan));
        return new RuleWalk(SingBoxConfig.Build(plan, TunnelCases.Environment(system)), World);
    }

    /// <summary>On Windows the system asks for all programs, so a question never says who wants to know.</summary>
    private static string Connect(RuleWalk walk, TunnelSystem system, string program, string target, string protocol, int port) =>
        walk.Connect(Program(system, program), target, protocol, port, asker: system == TunnelSystem.Windows ? @"C:\Windows\System32\svchost.exe" : null);

    private static string? Program(TunnelSystem system, string name) => name switch
    {
        "nobody" => null,
        "tor" => TunnelCases.WholeComputer(system).EnginePaths[0],
        "bridge" => TunnelCases.WholeComputer(system).EnginePaths[1],
        _ => system == TunnelSystem.Windows ? $@"C:\Programs\{name}.exe" : $"/usr/bin/{name}",
    };

    private static RoutingPlan Everything(TunnelSystem system, TrafficPath rest) => TunnelCases.WholeComputer(system) with
    {
        Default = rest,
        EngineUdp = true,
        Apps =
        [
            new(new(MatchKind.ExactPath, Program(system, "mail")!), TrafficPath.Tor, "a1B2"),
            new(new(MatchKind.ExactPath, Program(system, "notes")!), TrafficPath.Tor, null),
            new(new(MatchKind.ExactPath, Program(system, "chat")!), TrafficPath.Direct, null),
            new(new(MatchKind.ExactPath, Program(system, "game")!), TrafficPath.Blocked, null),
        ],
        Sites =
        [
            new(SiteKind.Domain, "bank.example", TrafficPath.Direct, []),
            new(SiteKind.Domain, "tracker.example", TrafficPath.Blocked, []),
            new(SiteKind.Category, "ads", TrafficPath.Blocked, [new("geosite-ads", new byte[] { 1 })]),
            new(SiteKind.AddressRange, "203.0.113.0/25", TrafficPath.Direct, []),
            new(SiteKind.AddressRange, "203.0.113.128/25", TrafficPath.Blocked, []),
            new(SiteKind.Country, "xx", TrafficPath.Direct, [new("geoip-xx", new byte[] { 1 })]),
            new(SiteKind.Country, "yy", TrafficPath.Blocked, [new("geoip-yy", new byte[] { 1 })]),
        ],
        AlwaysDirect = [IPEndPoint.Parse("192.0.2.80:3128")],
        Names = new(IPEndPoint.Parse("192.0.2.53:53"), ["corp.example"], ["front.example"]),
    };

    /// <summary>The cells of each line below the heading, without the mark that says where it was measured.</summary>
    private static IEnumerable<string[]> Rows(string table) => table.ReplaceLineEndings("\n").Split('\n').Skip(1)
        .Where(line => line.Length > 0)
        .Select(line => line.Split('|').Select(cell => cell.Split('[')[0].Trim()).ToArray());
}
