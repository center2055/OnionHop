using System.Collections.Immutable;
using OnionHop.Core.Connecting;
using OnionHop.Core.Computer;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>What gives a tunnel that stands a new plan, what the user hears of it, and what leaves it alone.</summary>
public sealed class TunnelChangeTests
{
    private static readonly AppRule Mail = new(new AppMatcher(MatchKind.Name, "mail.exe"), TrafficPath.Tor);

    /// <summary>
    /// The tunnel starts its program again for a new plan. Meanwhile Tor waits, and programs were past it if nothing is
    /// blocked. That is said, and so is it that programs from before the connect keep their old connections (#83).
    /// </summary>
    [Theory]
    [InlineData("apps", false)]
    [InlineData("apps", true)]
    [InlineData("sites", false)]
    [InlineData("mode", false)]
    [InlineData("home", false)]
    public async Task A_change_of_what_goes_through_Tor_gives_a_new_plan_and_says_if_programs_were_outside(string what, bool block)
    {
        await using var bench = new ConnectionBench();
        var first = ConnectionBench.Whole with { Block = block };
        await bench.ConnectedAsync(first);
        await bench.UntilAsync(shot => shot.Notices == (block ? ConnectionNotices.None : ConnectionNotices.OldConnections));
        var (before, shown) = (bench.Calls.All.Length, bench.Shown.Length);

        Assert.Null(await bench.ApplyAsync(what switch
        {
            "apps" => first with { Coverage = new Coverage.WholeComputer([Mail]) },
            "sites" => first with { Sites = [new SiteRule(SiteKind.Domain, "bank.example", TrafficPath.Direct)] },
            "mode" => first with { Coverage = new Coverage.SomeApps([Mail]) },
            _ => first with { AllowHomeNetwork = !first.AllowHomeNetwork },
        }));

        await bench.UntilTunnelIsBackAsync(shown);
        Assert.Equal(
            ["pause Tor", block ? "start tunnel with block" : "start tunnel", "let Tor go on", "check traffic", "Tor is ready", "check tunnel"],
            bench.Calls.All[before..].Take(6));
        Assert.Equal(!block, bench.Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>It goes only when the new tunnel stands, so nothing was outside and nothing of that kind is said.</summary>
    [Fact]
    public async Task A_block_that_is_switched_off_while_connected_goes_after_the_new_tunnel_stands()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        await bench.RunUntilAsync(shot => shot.Tunnel == TunnelCarrying.Yes, step: 0);
        var (before, shown) = (bench.Calls.All.Length, bench.Shown.Length);

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole));

        Assert.False((await bench.UntilTunnelIsBackAsync(shown)).TrafficBlocked);
        Assert.False(bench.Helper.IsBlocking);
        string[] steps = ["start tunnel", "release block"];
        Assert.Equal(steps, bench.Calls.All[before..].Where(steps.Contains));
        Assert.Equal(ConnectionNotices.None, bench.Service.Current.Notices);
    }

    /// <summary>Between two plans programs can be outside. The page must not call that fine, also not while there is no Tor.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task While_the_tunnel_gets_a_new_plan_nobody_calls_it_fine(bool isTorGone)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunUntilAsync(shot => shot.Tunnel == TunnelCarrying.Yes, step: 0);
        if (isTorGone)
        {
            bench.Engine.Script = _ => { };
            bench.Engine.Session.Exit(ReasonCode.EngineStopped);
            await bench.RunUntilAsync(shot => shot.State is ConnectionState.Reconnecting, step: 0);
        }

        var isStarting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mayGoOn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Helper.OnCall = (call, _) =>
        {
            if (call != "start tunnel") return Task.CompletedTask;
            isStarting.TrySetResult();
            return mayGoOn.Task;
        };
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole with { Coverage = new Coverage.WholeComputer([Mail]) }));

        await isStarting.Task.InTimeAsync();
        await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.No);
        mayGoOn.SetResult();
        await bench.UntilAsync(shot => shot.Tunnel == (isTorGone ? TunnelCarrying.NotSure : TunnelCarrying.Yes));
    }

    /// <summary>Whoever is told that the new rules are taken would otherwise read for a moment that the tunnel follows them already.</summary>
    [Theory]
    [InlineData("apps")]
    [InlineData("sites")]
    public async Task From_the_moment_on_in_which_new_rules_are_taken_the_old_tunnel_does_not_count_for_them(string what)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunUntilAsync(shot => shot.Tunnel == TunnelCarrying.Yes, step: 0);
        var before = bench.Shown.Length;

        var coverage = new Coverage.WholeComputer(what == "apps" ? [Mail] : []);
        ImmutableArray<SiteRule> sites = what == "sites" ? [new SiteRule(SiteKind.Domain, "bank.example", TrafficPath.Direct)] : [];
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole with { Coverage = coverage, Sites = sites }));
        await bench.UntilTunnelIsBackAsync(before);

        Assert.Equal(TunnelCarrying.No, bench.Shown.First(shot => ReferenceEquals(shot.Coverage, coverage)).Tunnel);
    }

    /// <summary>The helper has started another program, which has not heard yet that Tor is there. Without that word it asks nobody for names.</summary>
    [Fact]
    public async Task Whoever_goes_back_to_the_browser_and_then_to_the_computer_gets_a_tunnel_that_knows_of_Tor()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Request));
        await bench.RunUntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.NotApplicable }, step: 0);
        var before = bench.Calls.All.Length;

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole));
        await bench.RunUntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes }, step: 0);

        string[] ofTunnel = ["start tunnel", "Tor is ready", "check tunnel"];
        Assert.Equal(ofTunnel, bench.Calls.All[before..].Where(ofTunnel.Contains));
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>Tor may need a push after the pause, as after an end of the tunnel program. That is no failure of the new plan.</summary>
    [Fact]
    public async Task After_a_new_plan_Tor_gets_the_same_patience_as_after_an_end_of_the_tunnel_program()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunForAsync(3);
        var checks = 0;
        bench.OnCheck = cancel => ++checks == 1 ? ConnectionBench.HangAsync(cancel) : Task.FromResult<Reason?>(null);
        var before = bench.Calls.All.Length;

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole with { Coverage = new Coverage.WholeComputer([Mail]) }));
        await bench.RunUntilAsync(shot => checks > 1 && shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });

        Assert.Equal(2, bench.Calls.All[before..].Count(call => call == "pause Tor"));
        Assert.Single(bench.Engine.Starts);
        Assert.DoesNotContain("Failed", bench.States);
    }

    /// <summary>Else the names of devices at home would go to Tor, and the printer is gone (#92).</summary>
    [Fact]
    public async Task Another_network_with_other_endings_gives_a_new_plan_once_it_has_settled()
    {
        await using var bench = new ConnectionBench();
        bench.Network.SearchDomains = ["fritz.box"];
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunForAsync(3);

        bench.Network.SearchDomains = ["corp"];
        bench.Network.MoveTo(new NetworkKey("work"));
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Single(bench.Helper.Plans);
        await bench.RunUntilAsync(shot => bench.Helper.Plans.Count == 2 && shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });

        Assert.Equal(["fritz.box", "corp"], bench.Helper.Plans.Select(plan => Assert.Single(plan.Names.HomeSuffixes)));
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>
    /// For a moment there is no network at all, and a strange one calls itself like a website. A new plan each time would
    /// cut every connection for nothing.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("site.example")]
    [InlineData("fritz.box")]
    public async Task A_network_that_brings_no_new_ending_leaves_the_tunnel_alone(string? ending)
    {
        await using var bench = new ConnectionBench();
        bench.Network.SearchDomains = ["fritz.box"];
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunForAsync(3);

        bench.Network.SearchDomains = ending is null ? [] : [ending];
        bench.Network.MoveTo(new NetworkKey("train"));
        await bench.RunForAsync(10);

        Assert.Single(bench.Helper.Plans);
        Assert.Equal(TunnelCarrying.Yes, bench.Service.Current.Tunnel);
    }

    /// <summary>The network can be another one after the lid was closed, and no event tells it. The tunnel itself stays.</summary>
    [Fact]
    public async Task After_a_standby_it_is_looked_at_once_whether_the_connection_still_carries()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunForAsync(5);
        var before = bench.Calls.All.Length;

        // Shorter than the time between two looks.
        bench.Time.Advance(TimeSpan.FromMinutes(2));
        await bench.RunUntilAsync(_ => bench.Calls.All.Skip(before).Contains("check traffic"), most: 10);

        Assert.DoesNotContain(bench.Calls.All[before..], call => call.Contains("tunnel", StringComparison.Ordinal) && call != "check tunnel");
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The tunnel keeps one connection for all questions for names, and nobody could see that it stayed at the old relays.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_identity_also_counts_for_the_names_of_the_tunnel(bool withTunnel)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(withTunnel ? ConnectionBench.Whole : ConnectionBench.Request);

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());

        Assert.Equal(withTunnel, bench.Calls.All.Contains($"take a new route for {TunnelLogins.ForNames}"));
    }

    /// <summary>Who has the rule for one program wants another route for that one alone.</summary>
    [Fact]
    public async Task A_new_route_for_one_program_leaves_the_names_alone()
    {
        await using var bench = new ConnectionBench();
        bench.TunnelApps = [new AppRoute(Mail.App, TrafficPath.Tor, "a1B2")];
        await bench.ConnectedAsync(ConnectionBench.Whole);

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync(Mail.App));

        Assert.DoesNotContain($"take a new route for {TunnelLogins.ForNames}", bench.Calls.All);
    }

    /// <summary>On Windows a tool that switches off parts of IPv6 (#81). The tunnel works with IPv4 alone, so that is no failure.</summary>
    [Fact]
    public async Task A_system_that_refuses_IPv6_is_a_notice_and_no_failure()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.OnCall = (call, _) =>
        {
            if (call == "start tunnel") bench.Helper.Say(new HelperEvent.CoreExited(1, CoreProblem.Ipv6AddressRefused));
            return Task.CompletedTask;
        };

        var shot = await bench.ConnectedAsync(ConnectionBench.Whole);
        shot = await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.Yes);

        Assert.True(shot.Notices.HasFlag(ConnectionNotices.NoIpv6InTunnel));
        await bench.DisconnectAsync();
        Assert.Equal(ConnectionNotices.None, bench.Service.Current.Notices);
    }

    /// <summary>The proxy of a VPN or of a tool that is gone. Programs reach it before the tunnel sees them (3.7.5).</summary>
    [Fact]
    public async Task With_a_tunnel_the_proxy_of_somebody_else_is_told_and_left_alone()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.State = new ProxyState("127.0.0.1:7890", null, null);
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.UntilAsync(shot => shot.Notices.HasFlag(ConnectionNotices.ForeignProxy));

        bench.Proxy.State = new ProxyState(null, null, null);
        await bench.RunUntilAsync(shot => !shot.Notices.HasFlag(ConnectionNotices.ForeignProxy));
        bench.Proxy.State = new ProxyState("127.0.0.1:7890", null, null);
        await bench.RunUntilAsync(shot => shot.Notices.HasFlag(ConnectionNotices.ForeignProxy));

        Assert.DoesNotContain(bench.Calls.All, call => call.StartsWith("set proxy", StringComparison.Ordinal));
        Assert.Single(bench.Calls.All, "stop search for a proxy");
    }

    /// <summary>Whoever cannot switch it off is still better off with a tunnel than without one.</summary>
    [Fact]
    public async Task A_search_for_a_proxy_that_cannot_be_stopped_is_no_failure()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.AnswerToStopSearch = new Reason(ReasonCode.SystemProxyNotSet, "no");
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunUntilAsync(_ => bench.Log.Any(line => line.StartsWith("The system goes on searching for a proxy", StringComparison.Ordinal)), step: 0);
        Assert.Equal(TunnelCarrying.Yes, bench.Service.Current.Tunnel);
    }

    /// <summary>Nobody should say yes to a question for rights if the wish then cannot be had. What stands goes on.</summary>
    [Fact]
    public async Task A_change_to_something_that_this_version_cannot_do_is_refused_and_the_tunnel_stays()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.NoTunnel = new Reason(ReasonCode.NotInThisVersion, "To block the internet");

        Assert.Equal(ReasonCode.NotInThisVersion, (await bench.ApplyAsync(ConnectionBench.Blocked))?.Code);

        await bench.RunForAsync(2);
        Assert.Equal((TunnelCarrying.Yes, 1), (bench.Service.Current.Tunnel, bench.Helper.Plans.Count));
    }
}
