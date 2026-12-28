using Avalonia.Headless.XUnit;
using OnionHop.App.Start;
using OnionHop.App.Tests.Bridges;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Start;

/// <summary>What a connection that stands is asked for when the settings or the own list of bridges change.</summary>
public sealed class StandingWishesTests
{
    private static readonly string First = BridgeSamples.Five.All[0].Text, New = BridgeSamples.Obfs4("198.51.100.61:443", 6);

    /// <summary>Whoever has said no to Windows must not be asked again because they have chosen another language.</summary>
    [AvaloniaTheory]
    [InlineData(ReasonCode.AdminDeclined)]
    [InlineData(ReasonCode.NotInThisVersion)]
    public async Task A_mode_that_was_refused_does_not_come_back_with_another_setting(ReasonCode why)
    {
        await using var bench = await ConnectedAsync();
        RefuseTunnels(bench, why);
        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer));
        Assert.IsType<Coverage.WholeComputer>(Covered(bench));

        Change(bench, now => now.With(SettingsRegistry.Language, "de"));
        Assert.IsType<Coverage.Browser>(Covered(bench));
        Change(bench, now => now.With(SettingsRegistry.Language, "en").With(SettingsRegistry.ExitCountry, "SE"));

        Assert.Equal((typeof(Coverage.Browser), new RelayPin.Country("SE")), (Covered(bench).GetType(), bench.Connection.Request!.Route.Exit));
        Assert.Equal(CoverageMode.Computer, bench.Data.Settings.Current.Get(SettingsRegistry.Coverage));
        Assert.EndsWith("The connection goes on as before.", bench.Home.Ui.Sentence, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("the block")]
    [InlineData("another mode")]
    [InlineData("the same mode again")]
    public async Task It_comes_back_with_a_change_that_belongs_to_it(string what)
    {
        await using var bench = await ConnectedAsync();
        RefuseTunnels(bench, ReasonCode.AdminDeclined);
        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer));
        Change(bench, now => now.With(SettingsRegistry.Language, "de"));
        bench.Connection.WhyNot = _ => null;

        if (what == "the block") Change(bench, now => now.With(SettingsRegistry.Block, false));
        else if (what == "another mode") Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Apps));
        else bench.Home.Choices.TakeModeCommand.Execute(null);
        bench.Settle();

        Assert.IsNotType<Coverage.Browser>(Covered(bench));
        Assert.DoesNotContain("wie bisher", bench.Home.Ui.Sentence, StringComparison.Ordinal);
    }

    /// <summary>These two say what was wrong with the tunnel itself, so another block changes nothing about it.</summary>
    [AvaloniaTheory]
    [InlineData(ReasonCode.TunnelStartFailed)]
    [InlineData(ReasonCode.UpstreamProxyInsideTunnel)]
    public async Task A_tunnel_that_does_not_fit_is_asked_for_again_when_its_own_settings_change(ReasonCode why)
    {
        await using var bench = await ConnectedAsync();
        RefuseTunnels(bench, why);
        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer));

        Change(bench, now => now.With(SettingsRegistry.Block, false));
        Assert.IsType<Coverage.Browser>(Covered(bench));

        bench.Connection.WhyNot = _ => null;
        Change(bench, now => why == ReasonCode.TunnelStartFailed
            ? now.With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)])
            : now.With(SettingsRegistry.UpstreamAddress, new ProxyAddress("192.0.2.1", 1080)));
        Assert.IsType<Coverage.WholeComputer>(Covered(bench));
    }

    [AvaloniaFact]
    public async Task It_comes_back_with_Connect()
    {
        await using var bench = await ConnectedAsync();
        RefuseTunnels(bench, ReasonCode.AdminDeclined);
        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer));
        Change(bench, now => now.With(SettingsRegistry.Language, "de"));
        bench.Tell(Snapshots.Off);

        await bench.Home.PressCommand.ExecuteAsync(null);

        Assert.IsType<Coverage.WholeComputer>(Covered(bench));

        // This time the user has said yes, so the refusal of the last connection is not said again.
        bench.Connection.WhyNot = _ => null;
        bench.Tell(Homes.Connected(new Coverage.WholeComputer([])));
        Change(bench, now => now.With(SettingsRegistry.ExitCountry, "SE"));
        Assert.DoesNotContain("wie bisher", bench.Home.Ui.Sentence, StringComparison.Ordinal);
    }

    /// <summary>The question for admin rights can stand there for minutes, and meanwhile somebody chooses a country.</summary>
    [AvaloniaFact]
    public async Task What_was_changed_beside_a_refused_mode_is_taken()
    {
        await using var bench = await ConnectedAsync();
        RefuseTunnels(bench, ReasonCode.AdminDeclined);

        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.ExitCountry, "SE"));

        Assert.Equal((typeof(Coverage.Browser), new RelayPin.Country("SE")), (Covered(bench).GetType(), bench.Connection.Request!.Route.Exit));
        Assert.Equal(["apply", "apply"], bench.Connection.Calls);
    }

    /// <summary>Otherwise a Linux without a tool for the firewall would keep back every new rule.</summary>
    [AvaloniaFact]
    public async Task A_tunnel_that_stands_takes_new_rules_beside_a_refused_block()
    {
        await using var bench = await ConnectedAsync(Homes.Settings().With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.Block, false));
        bench.Connection.WhyNot = request => request.Block ? new Reason(ReasonCode.NoFirewallTool) : null;
        Change(bench, now => now.With(SettingsRegistry.Block, true));

        Change(bench, now => now.With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)]));

        Assert.Equal((typeof(Coverage.WholeComputer), false, 1), (Covered(bench).GetType(), bench.Connection.Request!.Block, bench.Connection.Request.Sites.Length));
    }

    /// <summary>A refused mode leaves the browser with Tor, so its switch has to work.</summary>
    [AvaloniaFact]
    public async Task The_switch_of_the_system_proxy_works_beside_a_refused_mode()
    {
        await using var bench = await ConnectedAsync();
        RefuseTunnels(bench, ReasonCode.AdminDeclined);
        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer));

        bench.Home.IsProtected = false;
        bench.Settle();

        Assert.IsType<Coverage.PortOnly>(Covered(bench));
    }

    [AvaloniaFact]
    public async Task An_exit_that_was_refused_does_not_keep_back_the_mode()
    {
        await using var bench = await ConnectedAsync();
        bench.Connection.WhyNot = request => request.Route.Exit is null ? null : new Reason(ReasonCode.CountryHasNoExit);
        Change(bench, now => now.With(SettingsRegistry.ExitCountry, "SE"));

        Change(bench, now => now.With(SettingsRegistry.Coverage, CoverageMode.Computer));

        Assert.Equal((typeof(Coverage.WholeComputer), default(RelayPin)), (Covered(bench).GetType(), bench.Connection.Request!.Route.Exit));
        Assert.StartsWith("No exit in this country right now.", bench.Home.Ui.Sentence, StringComparison.Ordinal);
    }

    /// <summary>A refusal that has nothing to do with what the user has changed is said once and not asked for ever.</summary>
    [AvaloniaTheory]
    [InlineData(ReasonCode.Internal)]
    [InlineData(ReasonCode.CountryHasNoExit)]
    public async Task A_refusal_that_nobody_expects_is_no_endless_loop(ReasonCode why)
    {
        await using var bench = await ConnectedAsync();
        bench.Connection.WhyNot = _ => new Reason(why);

        Change(bench, now => now.With(SettingsRegistry.TorPadding, true));

        Assert.Equal(["apply"], bench.Connection.Calls);
        Assert.EndsWith("The connection goes on as before.", bench.Home.Ui.Sentence, StringComparison.Ordinal);
    }

    /// <summary>#70: whoever adds a bridge wants to keep the connection that works.</summary>
    [AvaloniaFact]
    public async Task A_bridge_that_is_added_waits_for_the_next_connect_also_when_something_else_changes()
    {
        await using var bench = await ConnectedThroughAsync(First);

        bench.Data.Bridges.Update(own => own.Add(OwnBridges.Read(New)));
        bench.Settle();
        Change(bench, now => now.With(SettingsRegistry.Language, "de"));
        Assert.Equal(5, bench.Connection.Request!.Bridges.Own.Length);

        bench.Tell(Snapshots.Off);
        await bench.Home.PressCommand.ExecuteAsync(null);
        Assert.Equal(6, bench.Connection.Request!.Bridges.Own.Length);
    }

    [AvaloniaTheory]
    [InlineData("the one in use is deleted", true)]
    [InlineData("the one in use is switched off", true)]
    [InlineData("only another one is used", true)]
    [InlineData("the one in use gets another line", false)]
    [InlineData("another one is deleted", false)]
    [InlineData("another one is switched off", false)]
    [InlineData("a test has come", false)]
    [InlineData("only the one in use is used", false)]
    public async Task Only_a_bridge_in_use_that_goes_away_begins_a_new_connection(string what, bool isNew)
    {
        await using var bench = await ConnectedThroughAsync(First);
        var (used, other) = (BridgeSamples.Five.All[0].Identity, BridgeSamples.Five.All[1].Identity);

        bench.Data.Bridges.Update(own => what switch
        {
            "the one in use is deleted" => own.Remove(used),
            "the one in use is switched off" => own.Change(used, bridge => bridge with { IsOn = false }),
            "another one is deleted" => own.Remove(other),
            "another one is switched off" => own.Change(other, bridge => bridge with { IsOn = false }),
            "the one in use gets another line" => own.Change(used, _ => new OwnBridge(BridgeSamples.Obfs4("192.0.2.99:443", 1))),
            "only the one in use is used" => own.With(own.All.Select(bridge => bridge with { IsOn = bridge.Identity == used })),
            "only another one is used" => own.With(own.All.Select(bridge => bridge with { IsOn = bridge.Identity == other })),
            _ => own.WithTests(new Dictionary<string, LastTest> { [other] = new(Homes.Noon, Worked: true, 12) }),
        });
        bench.Settle();

        Assert.Equal((isNew ? bench.Data.Bridges.Current : BridgeSamples.Five).Usable, bench.Connection.Request!.Bridges.Own.AsEnumerable());
    }

    /// <summary>Tor has all bridges of its list and takes the next one when one falls silent.</summary>
    [AvaloniaFact]
    public async Task Tor_does_not_stay_on_a_bridge_that_was_taken_away_before_it_was_in_use()
    {
        await using var bench = await ConnectedThroughAsync(First);
        var second = BridgeSamples.Five.All[1];
        bench.Data.Bridges.Update(own => own.Remove(second.Identity));
        bench.Settle();
        Assert.Contains(second.Line, bench.Connection.Request!.Bridges.Own);

        bench.Tell(BridgeSamples.Through(second.Text));

        Assert.DoesNotContain(second.Line, bench.Connection.Request!.Bridges.Own);
    }

    /// <summary>Nobody may stay on a bridge that they have taken away only because its name is not known just then.</summary>
    [AvaloniaTheory]
    [InlineData(true, 4)]
    [InlineData(false, 5)]
    public async Task While_nobody_knows_which_bridge_is_in_use_every_one_that_goes_counts(bool goes, int bridges)
    {
        await using var bench = await ConnectedThroughAsync(First);
        bench.Tell(BridgeSamples.Through(First) with { Route = RouteInfo.Unknown });

        bench.Data.Bridges.Update(own => goes ? own.Remove(own.All[1].Identity) : own.Add(OwnBridges.Read(New)));
        bench.Settle();

        Assert.Equal(bridges, bench.Connection.Request!.Bridges.Own.Length);
    }

    /// <summary>A line for meek may have no fingerprint, so nobody can say that Tor is not at just that one.</summary>
    [AvaloniaTheory]
    [InlineData("in use", 5)]
    [InlineData("in use only later", 5)]
    [InlineData("never in use", 6)]
    public async Task A_bridge_without_a_fingerprint_that_goes_counts_unless_another_one_is_in_use(string when, int bridges)
    {
        var meek = new OwnBridge("meek_lite 192.0.2.20:80 url=https://meek.example.net/ front=cdn.example.org");
        await using var bench = await ConnectedThroughAsync(First, BridgeSamples.Five.With([.. BridgeSamples.Five.All, meek]));
        var throughMeek = BridgeSamples.Through(BridgeSamples.Plain("192.0.2.20:80", 9));
        if (when == "in use") bench.Tell(throughMeek);

        bench.Data.Bridges.Update(own => own.Remove(meek.Identity));
        bench.Settle();
        if (when == "in use only later") bench.Tell(throughMeek);

        Assert.Equal(bridges, bench.Connection.Request!.Bridges.Own.Length);
    }

    /// <summary>While Tor looks for a way nothing is lost by a new list, and the new bridge can be the one that works.</summary>
    [AvaloniaFact]
    public async Task While_Tor_connects_again_a_new_bridge_counts_at_once()
    {
        await using var bench = await ConnectedThroughAsync(First);
        bench.Tell(BridgeSamples.Through(First) with { State = new ConnectionState.Reconnecting(new Reason(ReasonCode.NoTraffic), Now: null, NextTry: null) });

        bench.Data.Bridges.Update(own => own.Add(OwnBridges.Read(New)));
        bench.Settle();

        Assert.Equal(6, bench.Connection.Request!.Bridges.Own.Length);
    }

    private static Coverage Covered(AppBench bench) => bench.Connection.Request!.Coverage;

    private static void RefuseTunnels(AppBench bench, ReasonCode why) =>
        bench.Connection.WhyNot = request => request.Coverage is Coverage.WholeComputer or Coverage.SomeApps ? new Reason(why) : null;

    private static void Change(AppBench bench, Func<AppSettings, AppSettings> change)
    {
        bench.Data.Settings.Update(change);
        bench.Settle();
        bench.Time.Advance(RunningApp.UntilRulesCount);
        bench.Settle();
    }

    private static async Task<AppBench> ConnectedAsync(AppSettings? settings = null)
    {
        var bench = await AppBench.OpenAsync(settings ?? Homes.Settings());
        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Tell(Homes.Connected());
        bench.Connection.Calls.Clear();
        return bench;
    }

    /// <summary>With the own list and this bridge of it.</summary>
    private static async Task<AppBench> ConnectedThroughAsync(string bridge, OwnBridges? list = null)
    {
        var bench = await AppBench.OpenAsync(Homes.Settings().With(SettingsRegistry.Bridges, BridgeUse.Own));
        bench.Data.Bridges.Update(_ => list ?? BridgeSamples.Five);
        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Tell(BridgeSamples.Through(bridge));
        return bench;
    }
}
