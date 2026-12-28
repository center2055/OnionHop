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
        await looking.Task.InTimeAsync();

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

        Assert.Null(await gone.InTimeAsync());
        Assert.Equal("release block", bench.Calls.All[^1]);
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        Assert.Equal(["Disconnecting", "Off"], bench.States[^2..]);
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
