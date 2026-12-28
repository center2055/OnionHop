using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>The tunnel program has ended and the helper starts it again. Tor is paused meanwhile.</summary>
public sealed class TunnelProgramAwayTests
{
    private static readonly HelperEvent Exited = new HelperEvent.CoreExited(1, CoreProblem.Unknown);
    private static readonly HelperEvent StartsAgain = Says(TunnelState.Starting);
    private static readonly HelperEvent IsBack = Says(TunnelState.Running);

    /// <summary>A Tor that is left alone without the tunnel loses all its connections, blames its relays and can need minutes.</summary>
    [Fact]
    public async Task While_the_tunnel_program_is_away_Tor_is_paused_and_goes_on_afterwards()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        var before = bench.Calls.All.Length;

        bench.Helper.Say(Exited);
        await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.No);
        await bench.RunUntilAsync(_ => bench.Calls.All.Length == before + 2, step: 0);
        Assert.Equal(["pause Tor", "Tor is not ready"], bench.Calls.All[before..]);
        bench.Helper.Say(StartsAgain);
        bench.Helper.Say(Exited);
        bench.Helper.Say(StartsAgain);
        bench.Helper.Say(IsBack);

        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });
        Assert.Equal(["let Tor go on", "check traffic", "Tor is ready", "check tunnel"], bench.Calls.All[(before + 2)..]);

        // Until a page has come through it again nobody knows whether it carries.
        TunnelCarrying[] afterwards = [TunnelCarrying.No, TunnelCarrying.NotSure, TunnelCarrying.Yes];
        Assert.Equal(afterwards, bench.Shown.SkipWhile(shot => shot.Tunnel != TunnelCarrying.No).Select(shot => shot.Tunnel).Distinct());
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The pause closes all routes, so the old address would be wrong from then on.</summary>
    [Fact]
    public async Task The_relays_from_before_the_pause_are_not_shown_any_more()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Route = RouteTo("SE");
            session.Report(100);
        };
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "SE" });

        bench.Helper.Say(Exited);
        await bench.UntilAsync(shot => shot is { Tunnel: TunnelCarrying.No, State: ConnectionState.Connected { Exit: null }, Route.Exit: null });
        var before = bench.Shown.Length;
        bench.Engine.Session.Route = RouteTo("NL");
        bench.Helper.Say(StartsAgain);
        bench.Helper.Say(IsBack);

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" });
        Assert.DoesNotContain(bench.Shown.Skip(before), shot => shot.Route.Exit?.Country == "SE");

        static RouteInfo RouteTo(string country) => RouteInfo.Unknown with { Knowledge = RouteKnowledge.Known, Exit = new RelayHop("one", country) };
    }

    /// <summary>The system leads programs past a tunnel that is not there, and only the block stops them. It is still true when all is well again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Without_the_block_it_is_said_that_programs_were_outside_meanwhile(bool block)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked with { Block = block });
        Assert.False(bench.Service.Current.Notices.HasFlag(ConnectionNotices.WereOutside));

        bench.Helper.Say(Exited);
        await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.No);
        bench.Helper.Say(StartsAgain);
        bench.Helper.Say(IsBack);

        var shot = await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });
        Assert.Equal(!block, shot.Notices.HasFlag(ConnectionNotices.WereOutside));
    }

    /// <summary>Sometimes Tor still thinks that its relays are gone. Then only being off for a moment helps, and at last a new Tor.</summary>
    [Theory]
    [InlineData(Transport.Obfs4, 15)]
    [InlineData(Transport.Snowflake, 40)]
    public async Task If_no_page_comes_after_that_Tor_is_pushed_three_times_and_then_started_again(Transport kind, int seconds)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: kind) with { Coverage = new Coverage.WholeComputer([]), Block = true });
        var before = bench.Calls.All.Length;
        bench.OnCheck = cancel => bench.Engine.Starts.Count == 1 ? ConnectionBench.HangAsync(cancel) : Task.FromResult<Reason?>(null);
        var lostAt = bench.Time.GetUtcNow();
        bench.Helper.Say(Exited);
        bench.Helper.Say(IsBack);

        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 2, step: 0.5, most: 500);

        string[] look = ["check traffic", "pause Tor", "let Tor go on"];
        Assert.Equal(
            ["pause Tor", "Tor is not ready", "let Tor go on", .. look, .. look, .. look, "check traffic", "stop Tor", "Tor is gone", "test bridges", "start Tor"],
            bench.Calls.All[before..].Take(17));
        Assert.True(bench.Time.GetUtcNow() - lostAt >= TimeSpan.FromSeconds(4 * seconds));

        Assert.True((await bench.UntilConnectedAsync(2)).TrafficBlocked);
        Assert.DoesNotContain(bench.Calls.All, call => call.StartsWith("stop tunnel", StringComparison.Ordinal));
    }

    /// <summary>Tor itself is fine then, but no program gets through any more, and that must not look like a connection.</summary>
    [Fact]
    public async Task A_tunnel_that_comes_back_and_does_not_carry_is_a_failure_and_the_block_stays()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.OnTunnelCheck = _ => Task.FromResult(TunnelCarrying.No);
        bench.Helper.Say(Exited);
        bench.Helper.Say(IsBack);

        Assert.Equal(ReasonCode.TunnelNotCarrying, (await bench.FailureAsync()).Code);
        Assert.True(bench.Service.Current.TrafficBlocked);
    }

    /// <summary>A paused Tor has no page to show. That says nothing about it, and a new one would only have to begin again.</summary>
    [Theory]
    [InlineData("a look is due")]
    [InlineData("a look is running")]
    [InlineData("the network changes")]
    [InlineData("a new route")]
    public async Task While_the_tunnel_program_is_away_nobody_looks_whether_Tor_carries(string what)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        var asks = new TaskCompletionSource();
        var isPaused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.OnCheck = async _ =>
        {
            asks.TrySetResult();
            await isPaused.Task.InTimeAsync();
            return new Reason(ReasonCode.NoTraffic);
        };
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        bench.Time.Advance(TimeSpan.FromSeconds(295));
        if (what == "a look is running") await bench.RunUntilAsync(_ => asks.Task.IsCompleted);
        var lost = bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting or ConnectionState.NoInternet);
        bench.Engine.Session.OnQuestion = async _ =>
        {
            isPaused.TrySetResult();

            // Tor takes its time for the answer, and the look sees no page at once.
            await Task.WhenAny(lost, Task.Delay(100, CancellationToken.None));
        };
        bench.Helper.Say(Exited);
        await isPaused.Task.InTimeAsync();
        if (what == "the network changes") bench.Network.MoveTo(new NetworkKey("other"));
        if (what == "a new route") Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());
        await bench.RunForAsync(20);
        Assert.Equal(what == "a look is running", asks.Task.IsCompleted);

        bench.OnCheck = _ => Task.FromResult<Reason?>(null);
        bench.Helper.Say(IsBack);
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });
        Assert.DoesNotContain(bench.States, state => state is "Reconnecting" or "NoInternet");
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>Without the tunnel nobody would ever tell Tor to go on.</summary>
    [Fact]
    public async Task Whoever_gives_up_the_tunnel_while_it_is_away_gets_his_Tor_back()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Say(Exited);
        await bench.RunUntilAsync(_ => bench.Calls.All.Contains("pause Tor"), step: 0);

        await bench.ConnectAsync(ConnectionBench.Request);

        await bench.RunUntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: true } && bench.Calls.All.Contains("let Tor go on"), step: 0);
        await bench.RunForAsync(5);
        Assert.Equal(1, bench.Calls.All.Count(call => call == "let Tor go on"));
    }

    /// <summary>
    /// The helper answers nothing while it starts its program again, which can take a minute. Only the word to stop ends that,
    /// so it must not wait behind another one.
    /// </summary>
    [Theory]
    [InlineData("connected")]
    [InlineData("trying")]
    [InlineData("a page has come")]
    public async Task A_disconnect_does_not_wait_for_a_tunnel_program_that_is_away(string during)
    {
        await using var bench = new ConnectionBench();
        if (during == "trying") bench.Engine.OnStart = cancel => ConnectionBench.HangAsync(cancel);
        if (during == "a page has come")
        {
            bench.OnCheck = _ =>
            {
                bench.Helper.Say(Exited);
                return Task.FromResult<Reason?>(null);
            };
        }

        await bench.ConnectAsync(ConnectionBench.Blocked);
        if (during == "connected") await bench.UntilAsync<ConnectionState.Connected>();
        if (during == "trying") await bench.RunUntilAsync(_ => bench.Calls.All.Contains("start Tor"), step: 0);
        if (during != "a page has come") bench.Helper.Say(Exited);
        await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.No);
        await bench.RunForAsync(1);

        await bench.DisconnectAsync();

        Assert.IsType<ConnectionState.Off>(bench.Service.Current.State);
        Assert.Contains("stop tunnel", bench.Calls.All);
        Assert.False(bench.Service.Current.TrafficBlocked);
    }

    /// <summary>The first start can need several goes. Tor stands outside of it then and loses nothing.</summary>
    [Fact]
    public async Task A_tunnel_program_that_ends_before_the_tunnel_stood_does_not_pause_Tor()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.OnCall = (call, _) =>
        {
            if (call == "start tunnel") bench.Helper.Say(Exited);
            return Task.CompletedTask;
        };
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await bench.RunForAsync(3);

        Assert.DoesNotContain("pause Tor", bench.Calls.All);
        Assert.Equal(["Tor is ready", "check tunnel", "stop search for a proxy"], bench.Calls.All[^3..]);
    }

    /// <summary>Otherwise nobody would ever know whether it carries: the looks after that one asked only Tor.</summary>
    [Fact]
    public async Task A_first_look_that_another_network_breaks_off_is_made_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        var looks = 0;
        bench.OnTunnelCheck = async cancel =>
        {
            if (++looks == 1) await ConnectionBench.HangAsync(cancel);
            return TunnelCarrying.Yes;
        };
        bench.Helper.Say(Exited);
        bench.Helper.Say(IsBack);
        await bench.RunUntilAsync(_ => looks == 1, step: 0);

        bench.Network.MoveTo(new("office"));

        await bench.RunUntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });
        Assert.Equal(2, looks);
    }

    [Fact]
    public async Task An_engine_that_starts_while_the_tunnel_is_away_waits_for_it()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = _ => { };
        await bench.ConnectAsync(ConnectionBench.Blocked with { Bridges = ConnectionBench.Bridges(BridgePolicy.Always).Bridges });
        await bench.Engine.Followed.InTimeAsync();
        bench.Helper.Say(Exited);
        await bench.RunUntilAsync(_ => bench.Calls.All.Contains("pause Tor"), step: 0);
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 2 && bench.Calls.All[^1] == "pause Tor", step: 0);

        bench.Helper.Say(IsBack);
        await bench.RunUntilAsync(_ => bench.Calls.All[^1] == "let Tor go on", step: 0);
        bench.Engine.Session.Report(100);

        await bench.UntilAsync<ConnectionState.Connected>();
    }

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.On, false, TorOnlyState.Off));
}
