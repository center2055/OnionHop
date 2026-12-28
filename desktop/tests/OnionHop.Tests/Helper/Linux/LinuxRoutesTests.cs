using OnionHop.Helper.Linux;

namespace OnionHop.Tests.Helper.Linux;

public sealed class LinuxRoutesTests
{
    private readonly FakeTools _tools = new();

    /// <summary>Ten of them stay when the tunnel program is ended by force, and IPv6 is dead with them (E1).</summary>
    [Fact]
    public void The_rules_of_a_dead_tunnel_program_go_and_all_others_stay()
    {
        var before = _tools.RouteRules.ToList();
        _tools.RouteRules.AddRange(["-4 7711: from all to 198.19.255.0/30 lookup 77110", "-4 7711: from all goto 7720", "-6 7720: not from all lookup 77110", "-4 9000: from all lookup 2022", "-6 7731: from all lookup main"]);

        new LinuxRoutes(_tools).Remove();

        Assert.Equal([.. before, "-4 9000: from all lookup 2022", "-6 7731: from all lookup main"], _tools.RouteRules);
    }

    [Fact]
    public void Marked_packets_are_led_back_before_the_tunnel_program_decides_and_not_after_it()
    {
        var before = _tools.RouteRules.ToList();
        var routes = new LinuxRoutes(_tools);

        routes.LeadMarkedBack();
        Assert.Contains("-4 7710: from all fwmark 77110 lookup 77110", _tools.RouteRules);
        Assert.Contains("-6 7710: from all fwmark 77110 lookup 77110", _tools.RouteRules);

        routes.Remove();
        Assert.Equal(before, _tools.RouteRules);
    }

    [Fact]
    public void Only_a_service_for_names_that_runs_is_told_to_ask_the_tunnel()
    {
        var isRunning = false;
        var names = new LinuxNames(_tools, () => isRunning);

        names.AskTunnel("OnionHop", ["corp.example", "lan"]);
        names.Forget();
        Assert.Empty(_tools.Calls.All);

        isRunning = true;
        names.AskTunnel("OnionHop", ["corp.example", "lan"]);
        Assert.Equal(["resolvectl dnssec OnionHop no", "resolvectl domain OnionHop ~. corp.example lan"], _tools.Calls.All);
    }

    /// <summary>The tunnel program has given it all names already.</summary>
    [Fact]
    public void Without_home_domains_the_adapter_only_needs_no_signatures()
    {
        new LinuxNames(_tools, () => true).AskTunnel("OnionHop", []);

        Assert.Equal(["resolvectl dnssec OnionHop no"], _tools.Calls.All);
    }
}
