using OnionHop.Helper.Linux;

namespace OnionHop.Tests.Helper.Linux;

/// <summary>One part that cannot be changed never keeps the others: names that stay closed are a computer without internet.</summary>
public sealed class LinuxTunnelRulesTests
{
    private readonly FakeTools _tools = new();

    [Fact]
    public void Everything_stands_beside_the_tunnel_and_is_gone_after_it()
    {
        var before = _tools.RouteRules.ToList();

        Rules().Add(onlySomeApps: true);
        Assert.Equal([NftRules.NamesTable, NftRules.CatchTable], _tools.Tables.Keys);
        Assert.Contains("-4 7710: from all fwmark 77110 lookup 77110", _tools.RouteRules);

        Rules().Remove();
        Assert.Empty(_tools.Tables);
        Assert.Equal(before, _tools.RouteRules);
    }

    /// <summary>The user goes from some apps to the whole computer while the tunnel stands.</summary>
    [Fact]
    public void The_rules_of_the_next_plan_replace_those_for_some_apps()
    {
        Rules().Add(onlySomeApps: true);

        Rules().Add(onlySomeApps: false);

        Assert.Equal([NftRules.NamesTable], _tools.Tables.Keys);
        Assert.DoesNotContain(_tools.RouteRules, rule => rule.Contains("7710:", StringComparison.Ordinal));
    }

    [Fact]
    public void Names_are_closed_and_opened_again_although_the_routes_cannot_be_changed()
    {
        _tools.Missing.Add("ip");

        Assert.Contains("no ip", Assert.Throws<IOException>(() => Rules().Add(onlySomeApps: false)).Message, StringComparison.Ordinal);
        Assert.Equal([NftRules.NamesTable], _tools.Tables.Keys);

        Assert.Throws<IOException>(Rules().Remove);
        Assert.Empty(_tools.Tables);
    }

    [Fact]
    public void The_routes_are_put_back_although_no_firewall_works()
    {
        var before = _tools.RouteRules.ToList();
        _tools.RouteRules.Add("-4 7711: from all goto 7720");
        _tools.Missing.UnionWith(["nft", "iptables"]);

        Assert.Throws<IOException>(() => Rules().Add(onlySomeApps: false));

        Assert.Equal(before, _tools.RouteRules);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_tool_for_the_routes_there_is_no_tunnel(bool isThere)
    {
        if (!isThere) _tools.Missing.Add("ip");

        if (isThere) Assert.Null(Rules().WhyNoTunnel);
        else Assert.Contains("iproute2", Rules().WhyNoTunnel);
    }

    private LinuxTunnelRules Rules() => new(_tools, new LinuxNames(_tools, () => false), [new NftFirewall(_tools), new IptablesFirewall(_tools, hasIpv6: true)]);
}
