using System.Collections.Frozen;
using System.Globalization;
using OnionHop.Core.Covering;
using OnionHop.Tests.Guards;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Tunnel;

/// <summary>
/// Walks through the rules for every row of routes.txt. GitHub does the same with the real sing-box (ci/tunnel-lab.py).
/// </summary>
public sealed class RuleOrderTests
{
    private static readonly FrozenDictionary<string, string[][]> Tables = ReadTables();

    private static readonly Outside World = new(
        Tables["addresses"].ToDictionary(row => row[0], row => row[1]),
        Tables["lists"].GroupBy(row => row[0]).ToDictionary(list => list.Key, list => list.Select(row => row[1]).ToArray()));

    [Theory]
    [InlineData(TunnelSystem.Windows, TrafficPath.Tor)]
    [InlineData(TunnelSystem.Windows, TrafficPath.Direct)]
    [InlineData(TunnelSystem.Linux, TrafficPath.Tor)]
    [InlineData(TunnelSystem.Linux, TrafficPath.Direct)]
    public void Every_connection_goes_where_the_table_says(TunnelSystem system, TrafficPath rest)
    {
        var walk = Walk(Everything(system, rest), system);

        Assert.True(Tables["connections"].Length > 60);
        Found.Nothing(Tables["connections"].Select(row =>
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

        Assert.True(Tables["questions"].Length > 25);
        Found.Nothing(Tables["questions"].Select(row =>
        {
            var answer = walk.Ask(Program(system, row[0]), row[1], row[2]);
            var expected = system == TunnelSystem.Linux ? row[3] : row[4];
            return answer == expected ? null : $"{row[0]} asks for {row[1]} {row[2]}: expected {expected}, but {answer}";
        }).OfType<string>());
    }

    /// <summary>
    /// The rules for countries and ranges need an answer from behind Tor. Without one a site goes the way of its program, and
    /// for a program in Tor that is never the direct one.
    /// </summary>
    [Theory]
    [InlineData(TunnelSystem.Linux)]
    [InlineData(TunnelSystem.Windows)]
    public void Without_the_right_server_behind_tor_nothing_goes_out_directly_that_belongs_into_tor(TunnelSystem system)
    {
        var config = SingBoxConfig.Build(Everything(system, TrafficPath.Tor), TunnelCases.Environment(system));

        Assert.True(Tables["server behind tor"].Length > 10);
        Found.Nothing(Tables["server behind tor"].Select(row =>
        {
            var walk = new RuleWalk(config, World) { HasAnswerBehindTor = row[0] == "the right one" };
            var (answer, goes) = (walk.Ask(Program(system, row[1]), row[2]), Connect(walk, system, row[1], row[2], "tcp", 443));
            return (answer, goes) == (row[3], row[4]) ? null : $"{row[0]}, {row[1]} to {row[2]}: expected {row[3]} and {row[4]}, but {answer} and {goes}";
        }).OfType<string>());
    }

    /// <summary>Another order must not stay unseen: each of these rules once stood in a wrong place in a plan or in 3.x.</summary>
    [Theory]
    [InlineData("Bridge programs do not wait for Tor (#80)", "bridge", "192.0.2.1", "tcp", 443, "direct")]
    [InlineData("Tor goes out before questions are taken over (#80)", "tor", "192.0.2.1", "tcp", 53, "direct")]
    [InlineData("UDP is refused for a program in Tor (3.7.11)", "mail", "site.example", "udp", 443, "refused")]
    [InlineData("UDP is left alone for a program that goes out directly (3.7.11)", "chat", "site.example", "udp", 443, "direct")]
    [InlineData("Blocked programs do not reach the home network", "game", "192.168.1.9", "tcp", 631, "refused")]
    [InlineData("Blocked sites win over direct ones (#55)", "mail", "ads.bank.example", "tcp", 443, "refused")]
    [InlineData("Own rules come before the one for the home network (#55)", "chat", "192.168.1.66", "tcp", 631, "refused")]
    [InlineData("The check goes through Tor although OnionHop itself goes out directly", "tor", "check.example", "tcp", 443, "Tor, login c4D5")]
    public void The_order_that_was_wrong_before_is_right(string why, string program, string target, string protocol, int port, string expected)
    {
        foreach (var system in (TunnelSystem[])[TunnelSystem.Windows, TunnelSystem.Linux])
        {
            Assert.True(expected == Connect(Walk(Everything(system, TrafficPath.Tor), system), system, program, target, protocol, port), $"{why}, {system}");
        }
    }

    [Fact]
    public void A_closed_home_network_is_closed_for_all_but_tor_and_what_the_user_has_chosen()
    {
        var plan = Everything(TunnelSystem.Linux, TrafficPath.Direct) with { AllowLocalNetwork = false };
        var walk = Walk(plan with { Sites = plan.Sites.Add(new(SiteKind.AddressRange, "192.168.1.77", TrafficPath.Direct, [])) }, TunnelSystem.Linux);

        Assert.Equal("refused", Connect(walk, TunnelSystem.Linux, "chat", "192.168.1.9", "tcp", 631));
        Assert.Equal("direct", Connect(walk, TunnelSystem.Linux, "chat", "192.168.1.77", "tcp", 631));
        Assert.Equal("refused", Connect(walk, TunnelSystem.Linux, "chat", "192.168.1.77", "tcp", 853));
        Assert.Equal("direct", Connect(walk, TunnelSystem.Linux, "tor", "192.168.1.9", "tcp", 9001));
    }

    /// <summary>
    /// While Tor is away its port refuses the question. The tunnel program would then give no answer at all, and nobody but
    /// it may give one: a question that goes to the network instead would name the site there.
    /// </summary>
    [Theory]
    [InlineData(TunnelSystem.Linux)]
    [InlineData(TunnelSystem.Windows)]
    public void A_server_that_does_not_answer_becomes_a_clear_failure_and_no_other_one_is_asked(TunnelSystem system)
    {
        var walk = new RuleWalk(SingBoxConfig.Build(Everything(system, TrafficPath.Tor), TunnelCases.Environment(system)), World) { HasAnswerBehindTor = false, HasAnswerInNetwork = false };

        Assert.Equal(["failed", "failed"], ((string[])["TXT", "MX"]).Select(type => walk.Ask(null, "site.example", type)));
        Assert.Equal("failed", walk.Ask(null, "printer.lan"));
        Assert.Equal("failed", walk.Ask(null, "front.example"));
        Assert.Equal("fake", walk.Ask(null, "country.example"));
    }

    /// <summary>In a cafe the network is a stranger. It must not hear what the computers in it look for.</summary>
    [Theory]
    [InlineData(TunnelSystem.Linux, "not there")]
    [InlineData(TunnelSystem.Windows, "empty")]
    public void A_closed_home_network_hears_no_names_but_those_of_the_bridge_programs(TunnelSystem system, string expected)
    {
        var walk = Walk(Everything(system, TrafficPath.Tor) with { AllowLocalNetwork = false }, system);

        Assert.Equal([expected, expected, expected], ((string[])["printer", "printer.lan", "printer.corp.example"]).Select(name => walk.Ask(null, name)));
        Assert.Equal(expected, walk.Ask(null, "9.1.168.192.in-addr.arpa", "PTR"));
        Assert.Equal("network", walk.Ask(null, "front.example"));
    }

    /// <summary>The network itself says what its ending is, so a strange one could ask for the names of all sites.</summary>
    [Theory]
    [InlineData("com", "site.com", "fake")]
    [InlineData("com", "www.site.com", "fake")]
    [InlineData("site.example", "www.site.example", "fake")]
    [InlineData("home", "printer.home", "network")]
    [InlineData("home", "www.site.example.home", "not there")]
    [InlineData("fritz.box", "printer.fritz.box", "network")]
    [InlineData("abc.onion", "abc.onion", "fake")]
    [InlineData("abc.onion", "a.b.abc.onion", "fake")]
    public void No_router_brings_the_names_of_sites_to_the_network(string ending, string name, string expected) =>
        Assert.Equal(expected, WithEndings(fromRouter: [ending], fromUser: []).Ask(null, name));

    [Theory]
    [InlineData("intern", "printer.intern", "network")]
    [InlineData("office.example", "printer.office.example", "network")]
    [InlineData("office.example", "www.site.example.office.example", "not there")]
    [InlineData("abc.onion", "a.abc.onion", "fake")]
    public void An_ending_that_the_user_typed_counts_for_all_but_onion_names(string ending, string name, string expected) =>
        Assert.Equal(expected, WithEndings(fromRouter: [], fromUser: [ending]).Ask(null, name));

    /// <summary>A name with .onion can also stand in a bridge line.</summary>
    [Fact]
    public void No_bridge_brings_an_onion_name_to_the_network()
    {
        var plan = Everything(TunnelSystem.Linux, TrafficPath.Tor);

        Assert.Equal("fake", Walk(plan with { Names = plan.Names with { EngineNames = ["abc.onion"] } }, TunnelSystem.Linux).Ask(null, "abc.onion"));
    }

    /// <summary>Every program on the computer can use this port, and with "only some apps" the way out behind it would be the direct one.</summary>
    [Theory]
    [InlineData(TrafficPath.Tor)]
    [InlineData(TrafficPath.Direct)]
    public void The_port_for_onion_names_is_for_nothing_else(TrafficPath rest)
    {
        var walk = Walk(Everything(TunnelSystem.Windows, rest) with { OnionProxyPort = 9081 }, TunnelSystem.Windows);
        string Through(string program, string target) => walk.ConnectThroughPort(TunnelCases.Program(TunnelSystem.Windows, program), target, 80);

        Assert.Equal(["Tor, login a1B2", "Tor", "Tor", "refused"], ((string[])["mail", "chat", "other", "game"]).Select(program => Through(program, "abc.onion")));
        Assert.All((string[])["site.example", "bank.example", "printer.lan", "abc.onion."], target => Assert.Equal("refused", Through("chat", target)));
    }

    [Fact]
    public void Each_way_to_choose_a_program_finds_it() => Found.Nothing(Tables["programs"].Select(row =>
    {
        var (plan, environment) = TunnelCases.All[$"{row[0]}.linux"];
        var goes = new RuleWalk(SingBoxConfig.Build(plan, environment), World).Connect(row[1], "site.example", "tcp", 443);
        return goes == row[2] ? null : $"{row[0]}, {row[1]}: expected {row[2]}, but {goes}";
    }).OfType<string>());

    /// <summary>WireGuard sends from the kernel, which has no program. Only Linux tells the kernel from a program that is gone.</summary>
    [Theory]
    [InlineData(TunnelSystem.Linux, TrafficPath.Direct, "direct")]
    [InlineData(TunnelSystem.Windows, TrafficPath.Direct, "refused")]
    [InlineData(TunnelSystem.Linux, TrafficPath.Tor, "refused")]
    public void Packets_of_the_linux_kernel_go_out_when_only_some_apps_use_tor(TunnelSystem system, TrafficPath rest, string expected) =>
        Assert.Equal(expected, Walk(Everything(system, rest), system).Connect(null, "192.0.2.1", "udp", 51820, user: 0));

    /// <summary>Windows gives a connection whose program has closed it to the process 0, and sing-box has this name for that one.</summary>
    [Theory]
    [InlineData(null, "tcp", "Tor")]
    [InlineData(":System Idle Process", "tcp", "Tor")]
    [InlineData(":System Idle Process", "udp", "refused")]
    [InlineData(":System", "tcp", "direct")]
    [InlineData(":System", "udp", "direct")]
    public void What_no_longer_has_a_program_on_Windows_does_not_go_out_directly(string? program, string protocol, string expected) =>
        Assert.Equal(expected, Walk(Everything(TunnelSystem.Windows, TrafficPath.Direct), TunnelSystem.Windows).Connect(program, "192.0.2.1", protocol, 443));

    /// <summary>
    /// A container, a virtual machine, or a chosen program that has hung up at once: nobody can tell them apart. A ping has no
    /// program either, and Tor cannot carry it.
    /// </summary>
    [Theory]
    [InlineData(TunnelSystem.Linux, "tcp", "Tor")]
    [InlineData(TunnelSystem.Linux, "udp", "refused")]
    [InlineData(TunnelSystem.Linux, "icmp", "direct")]
    [InlineData(TunnelSystem.Windows, "icmp", "direct")]
    public void Without_a_program_only_a_ping_goes_out_directly(TunnelSystem system, string protocol, string expected) =>
        Assert.Equal(expected, Walk(Everything(system, TrafficPath.Direct), system).Connect(null, "192.0.2.1", protocol, 443));

    /// <summary>Names were once asked through Tor even for direct sites, so nothing loaded while Tor was stuck (#92).</summary>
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

    /// <summary>No list may stop a connect (#68).</summary>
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

    private static RuleWalk WithEndings(IEnumerable<string> fromRouter, IEnumerable<string> fromUser)
    {
        var plan = Everything(TunnelSystem.Linux, TrafficPath.Tor);
        return Walk(plan with { Names = plan.Names with { HomeSuffixes = HomeEndings.For(fromRouter, fromUser), EngineNames = [] } }, TunnelSystem.Linux);
    }

    private static RuleWalk Walk(RoutingPlan plan, TunnelSystem system)
    {
        Assert.Null(PlanCheck.Check(plan));
        return new RuleWalk(SingBoxConfig.Build(plan, TunnelCases.Environment(system)), World);
    }

    /// <summary>On Windows the system asks for all programs, so a question never says who wants to know.</summary>
    private static string Connect(RuleWalk walk, TunnelSystem system, string program, string target, string protocol, int port)
    {
        var (address, saysName) = target.TrimEnd(')').Split(" (") is [var bare, var name] ? (bare, name) : (target, null);
        var asker = system == TunnelSystem.Windows ? @"C:\Windows\System32\svchost.exe" : null;
        return walk.Connect(Program(system, program), address, protocol, port, saysName: saysName, asker: asker);
    }

    private static string? Program(TunnelSystem system, string name) => name == "nobody" ? null : TunnelCases.Program(system, name);

    private static RoutingPlan Everything(TunnelSystem system, TrafficPath rest) => TunnelCases.Everything(system) with { Default = rest };

    /// <summary>The cells of each row, without the mark that says where it was measured.</summary>
    private static FrozenDictionary<string, string[][]> ReadTables() =>
        File.ReadAllText(Path.Combine(SourceTree.Desktop, "tests", "OnionHop.Tests", "Tunnel", "routes.txt")).ReplaceLineEndings("\n")
            .Split("\n== ").Skip(1)
            .Select(table => table.Split('\n'))
            .ToFrozenDictionary(lines => lines[0], lines => lines.Skip(1)
                .Where(line => line.Length > 0 && line[0] != '#')
                .Select(line => line.Split('|').Select(cell => cell.Split('[')[0].Trim()).ToArray()).ToArray());
}
