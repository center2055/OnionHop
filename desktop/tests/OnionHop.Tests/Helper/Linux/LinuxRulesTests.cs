using OnionHop.Helper.Linux;

namespace OnionHop.Tests.Helper.Linux;

/// <summary>What the rules say. That the real tools take them and what gets out behind them is seen by ci/tunnel-linux.sh.</summary>
public sealed class LinuxRulesTests
{
    private const string Sign = "meta skgid 77110 accept";

    [Fact]
    public void Names_of_the_home_network_are_closed_before_the_home_network_is_opened()
    {
        var rules = LinesOf(NftRules.Block(allowLocalNetwork: true), "out");

        InOrder(rules, "oifname { \"lo\", \"OnionHop\" } accept", Sign, "meta l4proto { tcp, udp } th dport { 53, 853 } jump refuse", "ip daddr { 10.0.0.0/8", "jump refuse");
        Assert.Equal("jump refuse", rules[^1]);
    }

    /// <summary>A made-up address looks like one at home, but outside the tunnel it leads nowhere.</summary>
    [Fact]
    public void Addresses_of_the_tunnel_are_closed_before_the_home_network_is_opened()
    {
        InOrder(LinesOf(NftRules.Block(allowLocalNetwork: true), "out"), "ip6 daddr { fd6f:6e69:6f6e::/48, fdfe:dcba:9876::/126 } jump refuse", "ip6 daddr { fc00::/7");
        InOrder(IptablesRules.Block(ipv6: true, allowLocalNetwork: true, []).Split('\n'), "-A ONIONHOP_BLOCK -d fd6f:6e69:6f6e::/48 -j REJECT", "-A ONIONHOP_BLOCK -d fc00::/7 -j RETURN");
    }

    /// <summary>iptables needs a file for each version. The order is that of nftables.</summary>
    [Theory]
    [InlineData(false, "198.19.255.0/30", "--sport 68 --dport 67", "--icmp-type port-unreachable", "-d 10.0.0.0/8")]
    [InlineData(true, "fdfe:dcba:9876::/126", "--sport 546 --dport 547", "--icmpv6-type port-unreachable", "-d fc00::/7")]
    public void Both_files_for_iptables_close_the_same_in_the_same_order(bool ipv6, string tunnel, string address, string error, string home)
    {
        var rules = IptablesRules.Block(ipv6, allowLocalNetwork: true, []).Split('\n');
        var output = rules.Where(rule => rule.StartsWith("-A ONIONHOP_BLOCK ", StringComparison.Ordinal)).ToList();
        var forward = rules.Where(rule => rule.StartsWith("-A ONIONHOP_FWD ", StringComparison.Ordinal)).ToList();

        InOrder(output, "-o OnionHop -j RETURN", $"-s {tunnel} -j DROP", "-m owner --gid-owner 77110 -j RETURN", $"{address} -j RETURN", $"{error} -j DROP", "-p tcp -m multiport --dports 53,853 -j REJECT", "-p udp -m multiport --dports 53,853 -j REJECT", $"{home} -j RETURN");
        InOrder(forward, "-i OnionHop -j RETURN", $"{error} -j DROP", "-p tcp -m multiport --dports 53,853 -j REJECT", "-p udp -m multiport --dports 53,853 -j REJECT", $"{home} -j RETURN");
        Assert.DoesNotContain(forward, rule => rule.Contains("77110", StringComparison.Ordinal));
        Assert.All((List<string>[])[output, forward], chain => Assert.Matches("^-A [A-Z_]+ -j REJECT --reject-with [a-z0-9-]+$", chain[^1]));
    }

    /// <summary>The kernel answers with a packet that holds the name that was asked for.</summary>
    [Theory]
    [InlineData("out")]
    [InlineData("through")]
    public void Error_messages_never_leave_and_neither_does_anything_else(string chain)
    {
        var rules = LinesOf(NftRules.Block(allowLocalNetwork: true), chain);

        InOrder(rules, "icmp type destination-unreachable icmp code port-unreachable drop", "icmpv6 type destination-unreachable icmpv6 code port-unreachable drop", "th dport { 53, 853 } jump refuse", "ip daddr { 10.0.0.0/8");
        Assert.Equal("jump refuse", rules[^1]);
    }

    [Fact]
    public void Without_the_home_network_nothing_at_home_is_open()
    {
        Assert.DoesNotContain("192.168", NftRules.Block(allowLocalNetwork: false));
        Assert.DoesNotContain("fc00", NftRules.Block(allowLocalNetwork: false));
        Assert.DoesNotContain("192.168", IptablesRules.Block(ipv6: false, allowLocalNetwork: false, []));
        Assert.DoesNotContain("fc00", IptablesRules.Block(ipv6: true, allowLocalNetwork: false, []));
    }

    /// <summary>A container or a virtual machine sends through this computer, and that is not "output".</summary>
    [Fact]
    public void What_the_computer_passes_on_is_closed_too()
    {
        var rules = LinesOf(NftRules.Block(allowLocalNetwork: false), "through");

        Assert.Contains("type filter hook forward priority 100; policy drop;", rules);
        Assert.Contains("oifname \"OnionHop\" accept", rules);
        Assert.DoesNotContain(Sign, rules);
        Assert.Contains("-I FORWARD 1 -j ONIONHOP_FWD", IptablesRules.Block(ipv6: false, allowLocalNetwork: false, []));
    }

    /// <summary>With "accept" a port that another firewall has closed would be open.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Iptables_never_accepts_in_the_place_of_another_firewall(bool ipv6) =>
        Assert.DoesNotContain("ACCEPT", IptablesRules.Block(ipv6, allowLocalNetwork: true, []) + IptablesRules.Names(ipv6, []));

    [Fact]
    public void A_question_for_a_name_past_the_tunnel_is_refused_and_everything_else_goes_on()
    {
        var rules = LinesOf(NftRules.Names, "out");

        InOrder(rules, "policy accept;", "oifname { \"lo\", \"OnionHop\" } accept", Sign, "meta l4proto { tcp, udp } th dport 53 reject");
        Assert.Equal("-A ONIONHOP_NAMES -p udp --dport 53 -j REJECT --reject-with icmp-admin-prohibited", IptablesRules.Names(ipv6: false, []).Split('\n')[^4]);
    }

    /// <summary>What leads the marked packets of the tunnel program back would let it talk to itself without an end.</summary>
    [Fact]
    public void The_tunnel_program_is_never_led_back_into_the_tunnel() =>
        InOrder(LinesOf(NftRules.Catch, "out"), "meta skgid 77110 return", "ct direction reply return", "meta mark set 77110");

    /// <summary>In one step with its forerunner: E2 lost packets with two.</summary>
    [Fact]
    public void Every_table_replaces_the_one_before_in_the_same_step() => Assert.All(
        (string[])[NftRules.Block(allowLocalNetwork: true), NftRules.Names, NftRules.Catch],
        rules =>
        {
            var lines = rules.Split('\n');
            Assert.Equal(lines[0] + " {", lines[2]);
            Assert.Equal("delete " + lines[0], lines[1]);
        });

    private static IReadOnlyList<string> LinesOf(string table, string chain) =>
        [.. table.Split('\n').Select(line => line.Trim()).SkipWhile(line => line != $"chain {chain} {{").Skip(1).TakeWhile(line => line != "}").Where(line => line.Length > 0)];

    private static void InOrder(IReadOnlyList<string> lines, params string[] parts)
    {
        var last = -1;
        foreach (var part in parts)
        {
            var place = lines.ToList().FindIndex(last + 1, line => line.Contains(part, StringComparison.Ordinal));
            Assert.True(place > last, $"\"{part}\" does not come after line {last}:\n{string.Join('\n', lines)}");
            last = place;
        }
    }
}
