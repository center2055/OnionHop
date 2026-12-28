using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>What stays closed after a failure, and who opens it again.</summary>
public sealed class ConnectionBlockTests
{
    private static readonly HelperEvent IsBack = Says(TunnelState.Running);
    private static readonly HelperEvent IsLost = Says(TunnelState.Off);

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
        bench.Helper.AnswerToRelease = bench.Helper.AnswerToRepair = new Reason(ReasonCode.BlockNotReleased);

        Assert.Equal(ReasonCode.BlockNotReleased, (await bench.Service.ReleaseTrafficAsync())?.Code);

        Assert.Equal((true, true), (bench.Service.Current.TrafficBlocked, bench.Service.Current.CleanUpNeeded));
        bench.Helper.AnswerToRelease = null;
        Assert.Null(await bench.Service.ReleaseTrafficAsync());
        Assert.Equal((false, false), (bench.Service.Current.TrafficBlocked, bench.Service.Current.CleanUpNeeded));
    }

    /// <summary>Home shows the button only if the state says so. The service is held here right after the answer.</summary>
    [Fact]
    public async Task Whoever_hears_that_the_block_did_not_go_away_already_sees_the_button()
    {
        using var isSeen = new ManualResetEventSlim();
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);
        bench.Helper.AnswerToRelease = bench.Helper.AnswerToRepair = new Reason(ReasonCode.BlockNotReleased);
        bench.OnLog = line =>
        {
            if (line == "Cleaned up" && bench.Calls.All.Contains("repair")) isSeen.Wait(Patience.Limit);
        };

        await bench.Service.ReleaseTrafficAsync().InTimeAsync();
        var seen = bench.Service.Current;
        isSeen.Set();

        Assert.Equal((true, true), (seen.TrafficBlocked, seen.CleanUpNeeded));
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
        Assert.Equal(["ask for rights", "release block", "start Tor"], bench.Calls.All[before..].Take(3));
        await bench.DisconnectAsync();
        Assert.Equal(1, bench.Calls.All.Count(call => call == "release block"));
    }

    /// <summary>It came after the look at the start: another OnionHop was killed only then. Without its tunnel nothing would reach Tor.</summary>
    [Fact]
    public async Task A_block_that_only_the_helper_has_found_goes_before_Tor_starts()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.OnCall = (call, _) =>
        {
            if (call == "ask for rights") bench.Helper.LeaveBlock();
            return Task.CompletedTask;
        };

        Assert.False((await bench.ConnectedAsync(ConnectionBench.Whole)).TrafficBlocked);

        Assert.Equal(["ask for rights", "release block", "start Tor"], bench.Calls.All.Take(3));
        Assert.False(bench.Helper.IsBlocking);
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
        await looking.Task.InTimeAsync();

        await bench.DisconnectAsync();

        Assert.Equal("release block", bench.Calls.All[^1]);
        Assert.False(bench.Service.Current.TrafficBlocked);
    }

    /// <summary>The helper mends it at once, and the user still has to hear of it: a program can have got out meanwhile.</summary>
    [Fact]
    public async Task A_block_with_a_hole_is_told_also_after_it_was_mended()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Running, BlockState.Damaged, false, TorOnlyState.Off)));
        await bench.UntilAsync(shot => shot is { TrafficBlocked: false, Notices: ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged });

        bench.Helper.Say(IsBack);

        await bench.UntilAsync(shot => shot is { TrafficBlocked: true, Notices: ConnectionNotices.BlockWasDamaged });
        await bench.DisconnectAsync();
        Assert.Equal(ConnectionNotices.None, bench.Service.Current.Notices);
    }

    /// <summary>No connection goes on any more, but its block does, and somebody takes away a part of it.</summary>
    [Fact]
    public async Task A_hole_is_told_also_after_the_connection_has_failed()
    {
        await using var bench = new ConnectionBench();
        await FailWithBlockAsync(bench);

        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Off, BlockState.Damaged, false, TorOnlyState.Off)));

        await bench.UntilAsync(shot => shot is { TrafficBlocked: false, HasBlock: true, State: ConnectionState.Failed });
        bench.Helper.Say(IsLost);
        await bench.UntilAsync(shot => shot is { TrafficBlocked: true, Notices: ConnectionNotices.BlockWasDamaged });
    }

    /// <summary>Closing OnionHop is a stop and no crash, so the block opens with it (3.13).</summary>
    [Fact]
    public async Task Closing_OnionHop_while_connected_lifts_the_block()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        Assert.True(bench.Helper.IsBlocking);

        await bench.Service.DisposeAsync().AsTask().InTimeAsync();

        Assert.False(bench.Helper.IsBlocking);
        Assert.Contains("stop tunnel", bench.Calls.All);
    }

    /// <summary>OnionHop was killed while nothing but Tor could get out. The next one finds that and has the button (3.8.3).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_block_that_stands_since_before_the_start_of_the_program_is_found_without_a_question(bool onlyApps)
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock(onlyApps);

        await bench.Service.CleanUpAsync();

        Assert.Equal((true, onlyApps), (bench.Service.Current.TrafficBlocked, bench.Service.Current.BlocksOnlyApps));
        Assert.DoesNotContain("ask for rights", bench.Calls.All);

        // The button. Only an administrator can lift it.
        Assert.Null(await bench.Service.ReleaseTrafficAsync());
        Assert.Equal(["ask for rights", "repair"], bench.Calls.All.Where(call => call is "ask for rights" or "repair"));
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
    }

    /// <summary>
    /// The command line or another user is connected, and that block stops nobody then. Its helper would let no other one lift
    /// it, so a button for that would ask for a password in vain.
    /// </summary>
    [Fact]
    public async Task The_block_of_a_connection_in_another_OnionHop_is_not_shown_as_ours()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock();
        bench.Helper.HasOther = true;

        await PassAsync(bench, bench.Service.CleanUpAsync());
        Assert.False(bench.Service.Current.HasBlock);

        Assert.False((await bench.ConnectedAsync()).HasBlock);
        await bench.DisconnectAsync();
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        Assert.DoesNotContain("ask for rights", bench.Calls.All);
    }

    /// <summary>Its helper is still putting the tunnel back at the next start, and at its end the block is left.</summary>
    [Fact]
    public async Task The_block_of_an_OnionHop_that_was_killed_a_moment_ago_is_found_when_its_helper_has_ended()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock();
        bench.Helper.HasOther = true;
        var began = bench.Time.GetUtcNow();

        await PassAsync(bench, bench.Service.CleanUpAsync(), () => bench.Helper.HasOther = bench.Time.GetUtcNow() - began < TimeSpan.FromSeconds(6));

        Assert.True(bench.Service.Current.TrafficBlocked);
    }

    /// <summary>The click counts more than knowing whose block it is.</summary>
    [Fact]
    public async Task A_connect_does_not_wait_until_it_is_known_whose_block_it_is()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock();
        bench.Helper.HasOther = true;
        var look = bench.Service.CleanUpAsync();

        await bench.ConnectedAsync();

        await look.InTimeAsync();
    }

    [Fact]
    public async Task If_the_user_says_no_the_block_stays_and_the_button_too()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock();
        await bench.Service.CleanUpAsync();
        bench.Helper.AnswerToPermission = new Reason(ReasonCode.AdminDeclined);

        Assert.Equal(ReasonCode.BlockNotReleased, (await bench.Service.ReleaseTrafficAsync())?.Code);

        Assert.True(bench.Service.Current.TrafficBlocked);
    }

    /// <summary>The browser alone needs no rights, but nothing gets to Tor through the block of a helper that is gone.</summary>
    [Fact]
    public async Task A_connect_without_a_tunnel_asks_for_rights_if_a_block_was_left()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock();
        await bench.Service.CleanUpAsync();

        Assert.False((await bench.ConnectedAsync()).TrafficBlocked);

        Assert.Equal(["ask for rights", "release block", "start Tor"], bench.Calls.All.Where(call => call is "ask for rights" or "release block" or "start Tor"));
    }

    /// <summary>Between the start of the program and the connect another OnionHop was killed.</summary>
    [Fact]
    public async Task A_block_is_also_found_at_the_moment_of_the_connect()
    {
        await using var bench = new ConnectionBench();
        await bench.Service.CleanUpAsync();
        bench.Helper.LeaveBlock();

        Assert.False((await bench.ConnectedAsync(ConnectionBench.Whole)).TrafficBlocked);

        Assert.Equal(["ask for rights", "release block", "start Tor"], bench.Calls.All.Where(call => call is "ask for rights" or "release block" or "start Tor"));
    }

    /// <summary>The new one takes its place without a gap.</summary>
    [Fact]
    public async Task A_connect_with_the_block_takes_the_one_that_was_left()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock(onlyApps: true);
        await bench.Service.CleanUpAsync();

        var now = await bench.ConnectedAsync(ConnectionBench.Blocked);

        Assert.Equal((true, false), (now.TrafficBlocked, now.BlocksOnlyApps));
        Assert.DoesNotContain("release block", bench.Calls.All);
        Assert.False(bench.Helper.WasOpen);
    }

    /// <summary>A power cut takes the block with it, and this program had only not looked since.</summary>
    [Fact]
    public async Task A_block_that_is_gone_by_itself_needs_no_question()
    {
        await using var bench = new ConnectionBench();
        bench.Helper.LeaveBlock();
        await bench.Service.CleanUpAsync();
        bench.Helper.LoseBlock();

        Assert.Null(await bench.Service.ReleaseTrafficAsync());

        Assert.False(bench.Service.Current.TrafficBlocked);
        Assert.DoesNotContain("ask for rights", bench.Calls.All);
    }

    /// <summary>The block comes first, and Tor only after the tunnel stands behind it: until then a browser gets nothing out.</summary>
    [Fact]
    public async Task While_Tor_connects_everything_is_blocked_already()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.OnStart = _ =>
        {
            Assert.True(bench.Helper.IsBlocking);
            return Task.CompletedTask;
        };

        await bench.ConnectedAsync(ConnectionBench.Blocked);

        Assert.All(bench.Shown.Where(shot => shot.State is ConnectionState.Connecting or ConnectionState.Checking or ConnectionState.Connected), shot => Assert.True(shot.TrafficBlocked));
    }

    /// <summary>Most of the network is closed then, so the user needs the button and the next connect has to get through.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_block_with_a_hole_can_still_be_taken_away_after_a_failure(bool byButton)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Running, BlockState.Damaged, false, TorOnlyState.Off)));
        bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Off, BlockState.Damaged, false, TorOnlyState.Off)));
        await bench.FailureAsync();
        Assert.Equal((false, ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged), (bench.Service.Current.TrafficBlocked, bench.Service.Current.Notices));
        var before = bench.Calls.All.Length;

        if (byButton)
        {
            bench.Helper.AnswerToRelease = bench.Helper.AnswerToRepair = new Reason(ReasonCode.BlockNotReleased);
            Assert.Equal(ReasonCode.BlockNotReleased, (await bench.Service.ReleaseTrafficAsync())?.Code);
            bench.Helper.AnswerToRelease = null;
            Assert.Null(await bench.Service.ReleaseTrafficAsync());
            Assert.Equal(["release block", "ask for rights", "repair", "release block"], bench.Calls.All[before..].Where(call => !call.Contains("proxy", StringComparison.Ordinal)));
            Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        }
        else
        {
            Assert.Equal(ConnectionNotices.None, (await bench.ConnectedAsync()).Notices);
            Assert.Equal(["ask for rights", "release block", "start Tor"], bench.Calls.All[before..].Take(3));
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

        Assert.Null(await gone.InTimeAsync());
        Assert.Equal("release block", bench.Calls.All[^1]);
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        Assert.Equal(["Disconnecting", "Off"], bench.States[^2..]);
    }

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.On, false, TorOnlyState.Off));

    /// <summary>Lets time pass until it is done.</summary>
    private static async Task PassAsync(ConnectionBench bench, Task work, Action? after = null)
    {
        await Patience.UntilAsync(() =>
        {
            if (work.IsCompleted) return true;
            bench.Time.Advance(TimeSpan.FromSeconds(0.5));
            after?.Invoke();
            return false;
        });
        await work;
    }

    private static async Task FailWithBlockAsync(ConnectionBench bench)
    {
        var script = bench.Engine.Script;
        bench.Engine.Script = session => session.Exit(ReasonCode.ConfigRefused);
        Assert.Equal(ReasonCode.ConfigRefused, (await bench.FailedAsync(ConnectionBench.Blocked)).Code);
        bench.Engine.Script = script;
    }
}
