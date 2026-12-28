using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>A connection with the tunnel: when it starts, when it is looked at, and when it is lost.</summary>
public sealed class ConnectionTunnelTests
{
    private static readonly HelperEvent Exited = new HelperEvent.CoreExited(1, CoreProblem.Unknown);
    private static readonly HelperEvent IsLost = Says(TunnelState.Off);

    /// <summary>If the helper gives up, programs would go out past Tor without a word. So the connection ends, and the block stays.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tunnel_that_does_not_come_back_ends_the_connection_and_the_block_stays(bool block) // (#81)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(block ? ConnectionBench.Blocked : ConnectionBench.Whole);
        bench.Helper.Say(Exited);
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Off, block ? BlockState.On : BlockState.Off, false, TorOnlyState.Off)));

        Assert.Equal(ReasonCode.TunnelStopped, (await bench.FailureAsync()).Code);
        Assert.Equal((block, TunnelCarrying.NotApplicable), (bench.Service.Current.TrafficBlocked, bench.Service.Current.Tunnel));
        Assert.Contains(block ? "stop tunnel, keep block" : "stop tunnel", bench.Calls.All);
    }

    /// <summary>With the block the tunnel stands before the tries, and it can also end during them.</summary>
    [Fact]
    public async Task A_tunnel_that_is_lost_during_the_tries_ends_them() // (#81)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(50);
        await bench.ConnectAsync(ConnectionBench.Blocked);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });
        bench.Helper.Say(IsLost);

        Assert.Equal(ReasonCode.TunnelStopped, (await bench.FailureAsync()).Code);
        Assert.Equal(["stop tunnel, keep block", "stop Tor", "Tor is gone"], bench.Calls.All[^3..]);
    }

    [Fact]
    public async Task A_tunnel_that_ends_while_it_is_looked_at_is_never_called_connected()
    {
        await using var bench = new ConnectionBench();
        bench.OnTunnelCheck = _ =>
        {
            bench.Helper.Say(IsLost);
            return Task.FromResult(TunnelCarrying.Yes);
        };

        Assert.Equal(ReasonCode.TunnelStopped, (await bench.FailedAsync(ConnectionBench.Whole)).Code);
        Assert.DoesNotContain("Connected", bench.States);
    }

    /// <summary>Another Wi-Fi comes while the tunnel starts. The helper takes back what was begun, so it has to be told again.</summary>
    [Fact]
    public async Task A_start_of_the_tunnel_that_was_broken_off_is_made_again()
    {
        await using var bench = new ConnectionBench();
        var starts = new TaskCompletionSource();
        bench.Helper.OnCall = (call, cancel) => call == "start tunnel with block" && starts.TrySetResult() ? ConnectionBench.HangAsync(cancel) : Task.CompletedTask;
        await bench.ConnectAsync(ConnectionBench.Blocked);
        await starts.Task.InTimeAsync();
        bench.Network.MoveTo(new NetworkKey("other"));

        Assert.True((await bench.UntilAsync<ConnectionState.Connected>()).TrafficBlocked);
        Assert.Equal(["ask for rights", "start tunnel with block", "start tunnel with block", "start Tor"], bench.Calls.All[..4]);
    }

    /// <summary>A program that hangs must not hold up what an engine without a life can never finish.</summary>
    [Theory]
    [InlineData("start tunnel with block")]
    [InlineData("check tunnel")]
    public async Task An_engine_that_ends_while_a_standing_connection_gets_a_tunnel_is_started_again(string during)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var hangs = new TaskCompletionSource();
        async Task HangOnceAsync(CancellationToken cancel)
        {
            if (hangs.TrySetResult()) await ConnectionBench.HangAsync(cancel);
        }

        bench.Helper.OnCall = (call, cancel) => call == during ? HangOnceAsync(cancel) : Task.CompletedTask;
        if (during == "check tunnel")
        {
            bench.OnTunnelCheck = async cancel =>
            {
                await HangOnceAsync(cancel);
                return TunnelCarrying.Yes;
            };
        }

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Blocked));
        await hangs.Task.InTimeAsync();
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes, SystemProxyOn: false, TrafficBlocked: true });
        Assert.Equal(2, bench.Engine.Starts.Count);
        Assert.DoesNotContain("Failed", bench.States);
        Assert.Contains("Reconnecting", bench.States);
    }

    [Fact]
    public async Task An_engine_that_ends_while_the_tunnel_is_looked_at_again_is_never_called_connected()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.OnTunnelCheck = _ =>
        {
            if (bench.Engine.Starts.Count == 2) bench.Engine.Session.Exit(ReasonCode.EngineStopped);
            return Task.FromResult(TunnelCarrying.Yes);
        };
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        await bench.RunUntilAsync(shot => bench.Engine.Starts.Count == 3 && shot.State is ConnectionState.Connected);

        Assert.Equal(2, bench.States.Count(state => state == "Connected"));
    }

    /// <summary>
    /// The bridge program finds the names of its bridges only if the tunnel knows them. The old plan does not, so with it the
    /// new Tor would never get out.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tunnel_that_stands_learns_about_other_bridges_before_Tor_starts_with_them(bool isBlocked)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole with { Block = isBlocked });
        var before = bench.Calls.All.Length;

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Bridges(BridgePolicy.Always) with { Coverage = ConnectionBench.Whole.Coverage, Block = isBlocked }));
        await bench.UntilConnectedAsync(2);

        string start = isBlocked ? "start tunnel with block" : "start tunnel";
        Assert.Equal(
            ["Tor is not ready", "stop Tor", "Tor is gone", start, "start Tor", "check traffic", "Tor is ready", "check tunnel"],
            bench.Calls.All[before..].Take(8));
        Assert.NotEmpty(bench.TunnelNeeds.Last().EngineNames);
    }

    [Fact]
    public async Task A_reconnect_leaves_tunnel_and_block_alone_and_tells_the_tunnel_that_Tor_is_away()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        var before = bench.Calls.All.Length;
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);

        Assert.Equal(["Tor is not ready", "stop Tor", "Tor is gone", "start Tor", "check traffic", "Tor is ready", "check tunnel"], bench.Calls.All[before..]);
        Assert.All(bench.Shown.SkipWhile(shot => shot.State is not ConnectionState.Connected), shot => Assert.True(shot.TrafficBlocked));
    }

    [Fact]
    public async Task A_tunnel_through_which_nothing_comes_is_never_called_connected() // (#83)
    {
        await using var bench = new ConnectionBench { OnTunnelCheck = _ => Task.FromResult(TunnelCarrying.No) };

        Assert.Equal(ReasonCode.TunnelNotCarrying, (await bench.FailedAsync(ConnectionBench.Whole)).Code);
        Assert.DoesNotContain("Connected", bench.States);
    }

    /// <summary>The site of the check can be down, and that is no reason to end a connection. But it is said, and does not stay open.</summary>
    [Theory]
    [InlineData(TunnelCarrying.Yes)]
    [InlineData(TunnelCarrying.No)]
    public async Task A_tunnel_that_nobody_is_certain_of_is_looked_at_again_until_somebody_is(TunnelCarrying inTheEnd)
    {
        await using var bench = new ConnectionBench();
        var looks = 0;
        bench.OnTunnelCheck = _ => Task.FromResult(++looks <= 3 ? TunnelCarrying.NotSure : inTheEnd);
        Assert.Equal(TunnelCarrying.NotSure, (await bench.ConnectedAsync(ConnectionBench.Whole)).Tunnel);

        var shot = await bench.RunUntilAsync(shot => shot is { Tunnel: TunnelCarrying.Yes } or { State: ConnectionState.Failed });

        Assert.Equal(4, looks);
        if (inTheEnd == TunnelCarrying.Yes) Assert.IsType<ConnectionState.Connected>(shot.State);
        else Assert.Equal(ReasonCode.TunnelNotCarrying, Assert.IsType<ConnectionState.Failed>(shot.State).Report.Main.Code);

        // From then on nobody asks for that site any more.
        await bench.RunForAsync(200);
        Assert.Equal(4, looks);
    }

    /// <summary>Then the tunnel cannot show a page either, and only a new Tor helps.</summary>
    [Fact]
    public async Task If_Tor_is_dead_an_uncertain_tunnel_is_not_blamed_for_it()
    {
        await using var bench = new ConnectionBench();
        bench.OnTunnelCheck = _ => Task.FromResult(TunnelCarrying.NotSure);
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.OnTunnelCheck = _ => Task.FromResult(bench.Engine.Starts.Count == 1 ? TunnelCarrying.No : TunnelCarrying.Yes);
        bench.OnCheck = _ => Task.FromResult(bench.Engine.Starts.Count == 1 ? new Reason(ReasonCode.NoTraffic) : null);

        await bench.RunUntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });

        Assert.DoesNotContain("Failed", bench.States);
        Assert.Equal(2, bench.Engine.Starts.Count);
    }

    /// <summary>Its lines hold addresses and sites, so they go where they are cleaned.</summary>
    [Fact]
    public async Task What_the_helper_says_by_the_way_goes_into_the_log()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Whole);
        bench.Helper.Say(new HelperEvent.LogLine("a line"));
        bench.Helper.Say(new HelperEvent.ListLeftOut("ads"));
        await bench.DisconnectAsync();
        bench.Helper.Say(new HelperEvent.LogLine("too late"));

        Assert.Contains("a line", bench.Log);
        Assert.Contains(bench.Log, line => line.Contains("ads", StringComparison.Ordinal));
        Assert.DoesNotContain("too late", bench.Log);
    }

    /// <summary>Whoever shows the rules has to know which of them do nothing (#68).</summary>
    [Fact]
    public async Task A_missing_and_a_broken_list_stop_no_connect_and_stand_in_the_state_68()
    {
        await using var bench = new ConnectionBench();
        bench.TunnelSites =
        [
            new(SiteKind.Domain, "bank.example", TrafficPath.Direct, []),
            new(SiteKind.Country, "de", TrafficPath.Direct, []),
            new(SiteKind.Country, "at", TrafficPath.Direct, [new("geoip-at", new byte[] { 1 })]),
            new(SiteKind.Category, "ads", TrafficPath.Blocked, [new("geosite-ads", new byte[] { 1 })]),
        ];
        bench.Helper.OnCall = (call, _) =>
        {
            if (call == "start tunnel") bench.Helper.Say(new HelperEvent.ListLeftOut("geosite-ads"));
            return Task.CompletedTask;
        };

        Assert.Equal(["geoip-de", "geosite-ads"], (await bench.ConnectedAsync(ConnectionBench.Whole)).ListsLeftOut);
        await bench.DisconnectAsync();
        Assert.Empty(bench.Service.Current.ListsLeftOut);
    }

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.On, false, TorOnlyState.Off));
}
