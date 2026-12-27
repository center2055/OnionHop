using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>A connection with the tunnel and the block, and what happens when one of them breaks.</summary>
public sealed class ConnectionTunnelTests
{
    private static readonly HelperEvent Exited = new HelperEvent.CoreExited(1, CoreProblem.Unknown);
    private static readonly HelperEvent StartsAgain = Says(TunnelState.Starting);
    private static readonly HelperEvent IsBack = Says(TunnelState.Running);
    private static readonly HelperEvent IsLost = Says(TunnelState.Off);

    /// <summary>Nobody is asked for rights for something that then does not come, and what stands goes on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tunnel_that_this_version_does_not_have_is_said_before_anything_happens(bool isConnected)
    {
        await using var bench = new ConnectionBench(noTunnel: new Reason(ReasonCode.NotInThisVersion, "The tunnel"));
        if (isConnected) await bench.ConnectedAsync();
        var before = bench.Calls.All;

        Assert.Equal(ReasonCode.NotInThisVersion, bench.Service.WhyNot(ConnectionBench.Blocked)?.Code);
        Assert.Null(bench.Service.WhyNot(ConnectionBench.Request));
        if (isConnected) Assert.Equal(ReasonCode.NotInThisVersion, (await bench.ApplyAsync(ConnectionBench.Blocked))?.Code);
        else Assert.Equal(ReasonCode.NotInThisVersion, (await bench.FailedAsync(ConnectionBench.Blocked)).Code);

        Assert.Equal(isConnected, bench.Service.Current.State is ConnectionState.Connected);
        Assert.DoesNotContain(bench.Calls.All[before.Length..], call => call != "check traffic");
    }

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
        Assert.Single(bench.Engine.Starts);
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
            await isPaused.Task;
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
        await isPaused.Task;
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
        Assert.Equal(["Tor is ready", "check tunnel"], bench.Calls.All[^2..]);
    }

    [Fact]
    public async Task An_engine_that_starts_while_the_tunnel_is_away_waits_for_it()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = _ => { };
        await bench.ConnectAsync(ConnectionBench.Blocked with { Bridges = ConnectionBench.Bridges(BridgePolicy.Always).Bridges });
        await bench.Engine.Followed;
        bench.Helper.Say(Exited);
        await bench.RunUntilAsync(_ => bench.Calls.All.Contains("pause Tor"), step: 0);
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 2 && bench.Calls.All[^1] == "pause Tor", step: 0);

        bench.Helper.Say(IsBack);
        await bench.RunUntilAsync(_ => bench.Calls.All[^1] == "let Tor go on", step: 0);
        bench.Engine.Session.Report(100);

        await bench.UntilAsync<ConnectionState.Connected>();
    }

    /// <summary>If the helper gives up, programs would go out past Tor without a word. So the connection ends, and the block stays.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tunnel_that_does_not_come_back_ends_the_connection_and_the_block_stays(bool block) // (#81)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(block ? ConnectionBench.Blocked : ConnectionBench.Whole);
        bench.Helper.Say(Exited);
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Off, block ? BlockState.On : BlockState.Off, false)));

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
        bench.OnTunnelCheck = async _ =>
        {
            bench.Helper.Say(IsLost);
            await Task.Delay(20, TestContext.Current.CancellationToken); // Time for the news to arrive.
            return TunnelCarrying.Yes;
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
        await starts.Task;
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
        await hangs.Task;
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

    /// <summary>What the user has just switched off must not lock him in because something else goes wrong.</summary>
    [Theory]
    [InlineData(BridgePolicy.Always, null, ReasonCode.PortBusy)]
    [InlineData(BridgePolicy.OnlyKind, Transport.Dnstt, ReasonCode.NoBridges)]
    public async Task A_block_that_the_user_has_switched_off_does_not_stay_after_a_failure(BridgePolicy bridges, Transport? kind, ReasonCode reason)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.PortBusy));

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Bridges(bridges, kind: kind) with { Coverage = ConnectionBench.Whole.Coverage }));

        Assert.Equal(reason, (await bench.FailureAsync()).Code);
        Assert.False(bench.Service.Current.TrafficBlocked);
        Assert.DoesNotContain("stop tunnel, keep block", bench.Calls.All);
    }

    /// <summary>This time the user wants no block, but he has not taken away the old one, and nothing else could tell him of it.</summary>
    [Fact]
    public async Task A_connect_that_fails_early_leaves_an_old_block_as_it_is()
    {
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);
        bench.IsOldVersionOpen = true;

        Assert.Equal(ReasonCode.OldVersionRunning, (await bench.FailedAsync()).Code);

        Assert.True(bench.Service.Current.TrafficBlocked);
        Assert.DoesNotContain("release block", bench.Calls.All);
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

    [Theory]
    [InlineData(TunnelCarrying.No)]
    [InlineData(TunnelCarrying.NotSure)]
    public async Task A_tunnel_through_which_nothing_comes_is_never_called_connected(TunnelCarrying seen) // (#83)
    {
        await using var bench = new ConnectionBench { OnTunnelCheck = _ => Task.FromResult(seen) };
        if (seen == TunnelCarrying.No)
        {
            Assert.Equal(ReasonCode.TunnelNotCarrying, (await bench.FailedAsync(ConnectionBench.Whole)).Code);
            Assert.DoesNotContain("Connected", bench.States);
        }
        else
        {
            Assert.Equal(TunnelCarrying.NotSure, (await bench.ConnectedAsync(ConnectionBench.Whole)).Tunnel);
        }
    }

    [Fact]
    public async Task The_block_stays_after_a_failure_until_the_user_takes_it_away()
    {
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);
        Assert.True(bench.Service.Current.TrafficBlocked);

        Assert.Null(await bench.Service.ReleaseTrafficAsync());

        Assert.Equal("release block", bench.Calls.All[^1]);
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        Assert.Equal(["Failed", "Disconnecting", "Off"], bench.States[^3..]);
    }

    [Fact]
    public async Task A_block_that_does_not_go_away_is_told_and_the_button_stays()
    {
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);
        bench.Helper.AnswerToRelease = new Reason(ReasonCode.BlockNotReleased);

        Assert.Equal(ReasonCode.BlockNotReleased, (await bench.Service.ReleaseTrafficAsync())?.Code);

        Assert.Equal((true, true), (bench.Service.Current.TrafficBlocked, bench.Service.Current.CleanUpNeeded));
        bench.Helper.AnswerToRelease = null;
        Assert.Null(await bench.Service.ReleaseTrafficAsync());
        Assert.Equal((false, false), (bench.Service.Current.TrafficBlocked, bench.Service.Current.CleanUpNeeded));
    }

    /// <summary>Nothing could reach Tor through the old block, and with a new one there is no moment in between.</summary>
    [Fact]
    public async Task The_next_connect_takes_the_old_block_over_or_away()
    {
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        Assert.DoesNotContain("release block", bench.Calls.All);
        await bench.DisconnectAsync();
        Assert.False(bench.Service.Current.TrafficBlocked);

        await FailWithBlockAsync(bench);
        var before = bench.Calls.All.Length;
        Assert.False((await bench.ConnectedAsync()).TrafficBlocked);
        Assert.Equal(["release block", "start Tor"], bench.Calls.All[before..].Take(2));
        await bench.DisconnectAsync();
        Assert.Equal(1, bench.Calls.All.Count(call => call == "release block"));
    }

    [Fact]
    public async Task An_old_block_also_goes_away_if_the_user_cancels_the_next_connect_early()
    {
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);
        var looking = new TaskCompletionSource();
        bench.OnFiles = async cancel =>
        {
            looking.SetResult();
            await ConnectionBench.HangAsync(cancel);
        };
        await bench.ConnectAsync();
        await looking.Task;

        await bench.DisconnectAsync();

        Assert.Equal("release block", bench.Calls.All[^1]);
        Assert.False(bench.Service.Current.TrafficBlocked);
    }

    [Fact]
    public async Task A_block_with_a_hole_is_told()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Running, BlockState.Damaged, false)));
        await bench.UntilAsync(shot => shot is { TrafficBlocked: false, Notices: ConnectionNotices.BlockDamaged });

        bench.Helper.Say(IsBack);

        await bench.UntilAsync(shot => shot is { TrafficBlocked: true, Notices: ConnectionNotices.None });
    }

    /// <summary>Most of the network is closed then, so the user needs the button and the next connect has to get through.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_block_with_a_hole_can_still_be_taken_away_after_a_failure(bool byButton)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Running, BlockState.Damaged, false)));
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Off, BlockState.Damaged, false)));
        await bench.FailureAsync();
        Assert.Equal((false, ConnectionNotices.BlockDamaged), (bench.Service.Current.TrafficBlocked, bench.Service.Current.Notices));
        var before = bench.Calls.All.Length;

        if (byButton)
        {
            bench.Helper.AnswerToRelease = new Reason(ReasonCode.BlockNotReleased);
            Assert.Equal(ReasonCode.BlockNotReleased, (await bench.Service.ReleaseTrafficAsync())?.Code);
            bench.Helper.AnswerToRelease = null;
            Assert.Null(await bench.Service.ReleaseTrafficAsync());
            Assert.Equal(["release block", "release block"], bench.Calls.All[before..]);
            Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        }
        else
        {
            Assert.Equal(ConnectionNotices.None, (await bench.ConnectedAsync()).Notices);
            Assert.Equal(["release block", "start Tor"], bench.Calls.All[before..].Take(2));
        }
    }

    /// <summary>The failure leaves the block and is almost undone when the user wants his internet back.</summary>
    [Fact]
    public async Task A_disconnect_while_a_failure_is_undone_takes_the_block_away_too()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Say(IsLost);
        await bench.RunUntilAsync(_ => bench.Calls.All[^1] == "stop Tor", step: 0);
        Assert.Contains("stop tunnel, keep block", bench.Calls.All);

        var gone = bench.Service.ReleaseTrafficAsync();
        gate.SetResult();

        Assert.Null(await gone);
        Assert.Equal("release block", bench.Calls.All[^1]);
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        Assert.Equal(["Disconnecting", "Off"], bench.States[^2..]);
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

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.On, false));

    private static async Task FailWithBlockAsync(ConnectionBench bench)
    {
        var script = bench.Engine.Script;
        bench.Engine.Script = session => session.Exit(ReasonCode.ConfigRefused);
        Assert.Equal(ReasonCode.ConfigRefused, (await bench.FailedAsync(ConnectionBench.Blocked)).Code);
        bench.Engine.Script = script;
    }
}
