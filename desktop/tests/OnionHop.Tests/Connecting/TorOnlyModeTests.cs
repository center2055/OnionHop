using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>While only Tor may reach the internet, nothing is led past it: the tunnel program would take the rest out with it (#94).</summary>
public sealed class TorOnlyModeTests
{
    private static readonly AppRule Mail = new(new(MatchKind.Name, "mail.exe"), TrafficPath.Tor);
    private static readonly AppRule Game = new(new(MatchKind.Name, "game.exe"), TrafficPath.Direct);
    private static readonly AppRule Spy = new(new(MatchKind.Name, "spy.exe"), TrafficPath.Blocked);
    private static readonly SiteRule Bank = new(SiteKind.Domain, "bank.example", TrafficPath.Direct);
    private static readonly SiteRule Ads = new(SiteKind.Domain, "ads.example", TrafficPath.Blocked);

    private static readonly ConnectionRequest Apps = ConnectionBench.Whole with { Coverage = new Coverage.SomeApps([Mail, Game, Spy]), Sites = [Bank, Ads] };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Everything_goes_through_Tor_whatever_the_rules_say(bool onlySomeApps)
    {
        await using var bench = new ConnectionBench();
        bench.Helper.Switch(TorOnlyState.On);

        var now = await bench.ConnectedAsync(onlySomeApps ? Apps : Apps with { Coverage = new Coverage.WholeComputer([Mail, Game, Spy]) });

        Assert.Equal(TorOnlyState.On, now.TorOnly);
        Assert.Equal([Mail, Spy], Assert.IsType<Coverage.WholeComputer>(now.Coverage).Apps);
        Assert.Equal(TrafficPath.Tor, Assert.Single(bench.Helper.Plans).Default);
        Assert.Equal([Ads], Assert.Single(bench.TunnelNeeds).Request.Sites);
    }

    [Fact]
    public async Task The_browser_alone_stays_the_browser_alone_and_asks_for_no_rights()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.Switch(TorOnlyState.On);

        Assert.IsType<Coverage.Browser>((await bench.ConnectedAsync()).Coverage);

        Assert.DoesNotContain("ask for rights", bench.Calls.All);
    }

    /// <summary>3.13 or the command line can do that at any time.</summary>
    [Fact]
    public async Task Switched_on_by_somebody_else_a_connection_that_stands_follows_at_once()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(Apps);

        bench.Helper.Switch(TorOnlyState.On);
        await bench.UntilAsync(shot => shot is { TorOnly: TorOnlyState.On, Coverage: Coverage.WholeComputer, State: ConnectionState.Connected });
        await bench.RunUntilAsync(_ => bench.Helper.Plans.Count == 2, step: 0);
        Assert.Equal([TrafficPath.Direct, TrafficPath.Tor], bench.Helper.Plans.Select(plan => plan.Default));

        bench.Helper.Switch(TorOnlyState.Off);
        await bench.UntilAsync(shot => shot is { TorOnly: TorOnlyState.Off, Coverage: Coverage.SomeApps { Apps.Length: 3 }, State: ConnectionState.Connected });
        await bench.RunUntilAsync(_ => bench.Helper.Plans.Count == 3, step: 0);
        Assert.Equal([TrafficPath.Direct, TrafficPath.Tor, TrafficPath.Direct], bench.Helper.Plans.Select(plan => plan.Default));
    }

    [Fact]
    public async Task A_wish_that_could_not_be_had_does_not_come_with_it()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(Apps);
        bench.NoTunnel = new Reason(ReasonCode.UpstreamProxyInsideTunnel);
        Assert.NotNull(await bench.ApplyAsync(Apps with { AllowHomeNetwork = false }));
        bench.NoTunnel = null;

        bench.Helper.Switch(TorOnlyState.On);

        await bench.UntilAsync(shot => shot is { Coverage: Coverage.WholeComputer, State: ConnectionState.Connected });
        await bench.RunUntilAsync(_ => bench.Helper.Plans.Count == 2, step: 0);
        Assert.True(bench.TunnelNeeds.Last().Request.AllowHomeNetwork);
    }

    /// <summary>The firewall knows programs by their path, so they have to be in their place first.</summary>
    [Fact]
    public async Task Switched_on_the_firewall_hears_of_the_programs_of_Tor()
    {
        await using var bench = new ConnectionBench();
        var isPrepared = false;
        bench.OnFiles = _ =>
        {
            isPrepared = true;
            return Task.CompletedTask;
        };

        Assert.Null(await bench.Service.SetTorOnlyAsync(true, TestContext.Current.CancellationToken));

        Assert.True(isPrepared);
        Assert.False(bench.AreFilesInUse);
        Assert.Equal([Path.Combine("engines", "tor", "tor")], bench.Helper.TorOnlyPrograms);
        await bench.UntilAsync(shot => shot.TorOnly == TorOnlyState.On);

        Assert.Null(await bench.Service.SetTorOnlyAsync(false, TestContext.Current.CancellationToken));
        await bench.UntilAsync(shot => shot.TorOnly == TorOnlyState.Off);
    }

    [Fact]
    public async Task A_refusal_is_told_and_nothing_is_called_on()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.AnswerToTorOnly = new Reason(ReasonCode.TorOnlyRefused, "The Windows firewall is off (Public).");

        Assert.Equal(ReasonCode.TorOnlyRefused, (await bench.Service.SetTorOnlyAsync(true, TestContext.Current.CancellationToken))?.Code);

        Assert.Equal(TorOnlyState.Off, bench.Service.Current.TorOnly);
    }

    /// <summary>Then nobody has said that the firewall is closed, and the user would look in vain for the reason why he is offline.</summary>
    [Fact]
    public async Task A_helper_that_ends_after_the_firewall_has_changed_does_not_hide_the_mode()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.AnswerToTorOnly = new Reason(ReasonCode.TunnelStopped);
        bench.Helper.Switch(TorOnlyState.On);

        Assert.Equal(ReasonCode.TunnelStopped, (await bench.Service.SetTorOnlyAsync(true, TestContext.Current.CancellationToken))?.Code);

        await bench.UntilAsync(shot => shot.TorOnly == TorOnlyState.On);
    }

    /// <summary>A full disk must not keep a computer offline.</summary>
    [Fact]
    public async Task To_switch_it_off_the_programs_of_Tor_do_not_have_to_be_in_their_place()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.Switch(TorOnlyState.On);
        await bench.Service.CleanUpAsync();
        bench.OnFiles = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));

        Assert.Null(await bench.Service.SetTorOnlyAsync(false, TestContext.Current.CancellationToken));

        await bench.UntilAsync(shot => shot.TorOnly == TorOnlyState.Off);
    }

    /// <summary>It is no part of a connection, so no end of one switches it off, and neither does "Repair".</summary>
    [Fact]
    public async Task It_is_shown_since_the_start_of_the_program_and_stays()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.Switch(TorOnlyState.On);
        await bench.Service.CleanUpAsync();
        Assert.Equal(TorOnlyState.On, bench.Service.Current.TorOnly);

        await bench.ConnectedAsync(ConnectionBench.Blocked);
        await bench.DisconnectAsync();
        await bench.Service.RepairAsync();

        Assert.Equal(TorOnlyState.On, bench.Service.Current.TorOnly);
        Assert.DoesNotContain("Tor-only off", bench.Calls.All);
    }
}
