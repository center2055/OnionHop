using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>A start of the tunnel or a new plan that does not come to its end, because something else happens during it.</summary>
public sealed class TunnelBrokenOffTests
{
    private static readonly ConnectionRequest OtherApps = ConnectionBench.Whole with
    {
        Coverage = new Coverage.WholeComputer([new AppRule(new AppMatcher(MatchKind.ExactPath, @"C:\Tools\mail.exe"), TrafficPath.Direct)]),
    };

    /// <summary>The helper takes away what it has begun, so programs are outside until the next start.</summary>
    [Fact]
    public async Task If_a_new_plan_is_broken_off_the_user_hears_that_programs_were_outside()
    {
        await using var bench = new ConnectionBench();
        await BreakOffANewPlanAsync(bench);

        var shot = await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });

        Assert.True(shot.Notices.HasFlag(ConnectionNotices.WereOutside), $"{shot.Notices}");
        Assert.Equal(2, bench.Engine.Starts.Count);
    }

    /// <summary>Nothing was in the tunnel yet, so what was online before is all there is to say.</summary>
    [Fact]
    public async Task If_the_first_start_is_broken_off_the_next_one_still_tells_of_old_connections()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await BreakOffAsync(bench, ConnectionBench.Whole);

        var shot = await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });

        Assert.Equal(ConnectionNotices.OldConnections, shot.Notices);
    }

    /// <summary>Tor is paused for a new plan. If nobody wants a tunnel any more, no news of it will ever let Tor go on.</summary>
    [Fact]
    public async Task Whoever_goes_back_to_the_browser_then_gets_a_Tor_that_is_not_paused()
    {
        await using var bench = new ConnectionBench();
        await BreakOffANewPlanAsync(bench, ConnectionBench.Request);

        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: true });

        Assert.DoesNotContain("pause Tor", bench.Calls.All.SkipWhile(call => call != "Tor is gone"));
    }

    /// <summary>No page comes then, and the helper brings its program back in a moment.</summary>
    [Fact]
    public async Task A_tunnel_program_that_ends_during_the_first_look_is_no_tunnel_that_does_not_carry()
    {
        await using var bench = new ConnectionBench();
        var looks = 0;
        bench.OnTunnelCheck = async _ =>
        {
            if (++looks > 1) return TunnelCarrying.Yes;
            bench.Helper.Say(new HelperEvent.CoreExited(1, CoreProblem.Unknown));
            bench.Helper.Say(Says(TunnelState.Starting));
            await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.No);
            bench.Helper.Say(Says(TunnelState.Running));
            await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.NotSure);
            return TunnelCarrying.No;
        };

        await bench.ConnectAsync(ConnectionBench.Whole);

        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes } or { State: ConnectionState.Failed });
        Assert.DoesNotContain("Failed", bench.States);
    }

    /// <summary>The page came before the end, so it says nothing about now. Whatever comes next is heard.</summary>
    [Theory]
    [InlineData("it comes back", "Connected")]
    [InlineData("it is lost", "Failed")]
    [InlineData("a disconnect", "Off")]
    public async Task While_the_tunnel_program_is_away_nobody_is_called_connected(string next, string end)
    {
        await using var bench = new ConnectionBench();
        var looks = 0;
        bench.OnTunnelCheck = _ =>
        {
            if (++looks == 1) bench.Helper.Say(new HelperEvent.CoreExited(1, CoreProblem.Unknown));
            return Task.FromResult(TunnelCarrying.Yes);
        };
        await bench.ConnectAsync(ConnectionBench.Whole);
        await bench.UntilAsync(shot => shot.Tunnel == TunnelCarrying.No);
        await bench.RunForAsync(5);
        Assert.DoesNotContain("Connected", bench.States);
        Assert.Equal(TunnelCarrying.No, bench.Service.Current.Tunnel);

        if (next == "it comes back") bench.Helper.Say(Says(TunnelState.Running));
        if (next == "it is lost") bench.Helper.Say(Says(TunnelState.Off));
        if (next == "a disconnect") await bench.DisconnectAsync();

        await bench.UntilAsync(_ => bench.States[^1] == end);
        Assert.Equal(next == "it comes back", looks > 1);
    }

    private static async Task BreakOffANewPlanAsync(ConnectionBench bench, ConnectionRequest? next = null)
    {
        await bench.ConnectedAsync(ConnectionBench.Whole);
        await BreakOffAsync(bench, OtherApps, next);
    }

    /// <summary>Tor ends while the helper is at it, and just before that the user can want something else.</summary>
    private static async Task BreakOffAsync(ConnectionBench bench, ConnectionRequest wanted, ConnectionRequest? next = null)
    {
        var hangs = new TaskCompletionSource();
        bench.Helper.OnCall = (call, cancel) => call == "start tunnel" && (hangs.TrySetResult() || next is not null) ? ConnectionBench.HangAsync(cancel) : Task.CompletedTask;
        Assert.Null(await bench.ApplyAsync(wanted));
        await hangs.Task.InTimeAsync();

        // What is shown comes a moment behind the helper, and until then the old tunnel would be taken for the next one.
        await bench.UntilAsync(shot => shot.Tunnel != TunnelCarrying.Yes);
        if (next is not null) await bench.ConnectAsync(next);
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
    }

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.Off, false, TorOnlyState.Off));
}
