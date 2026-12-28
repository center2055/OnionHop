using System.Collections.Concurrent;
using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Covering;

/// <summary>What the helper says and what it answers come on two ways, so the one can be read long after the other.</summary>
public sealed class TunnelKeeperTests : IAsyncDisposable
{
    private static readonly TunnelNeeds Needs = new(ConnectionBench.Whole, new EngineFolders("engines"), [], WithSnowflake: false, SearchDomains: []);

    private static readonly Reason HasEnded = new(ReasonCode.TunnelStopped, "The helper has ended.");

    private readonly FakeTunnelHost _host = new(new CallLog());
    private readonly ConcurrentQueue<RunEvent> _posted = new();
    private readonly TaskCompletionSource _maySay = new();
    private readonly TunnelKeeper _keeper;

    public TunnelKeeperTests() => _keeper = new TunnelKeeper(
        new TunnelParts(_host, _ => [], Plan, (_, _, _) => Task.FromResult(TunnelCarrying.Yes), _ => null),
        new EngineSlot(),
        _ => { },
        _posted.Enqueue,
        line =>
        {
            // Holds up everything that comes behind it.
            if (line == "wait") _maySay.Task.Wait(TimeSpan.FromSeconds(10));
            if (line == "break") throw new IOException("The log is gone.");
        });

    public async ValueTask DisposeAsync()
    {
        await _keeper.DisposeAsync();
        await _host.DisposeAsync();
    }

    [Fact]
    public async Task What_an_earlier_tunnel_has_said_is_no_loss_of_the_new_one()
    {
        _host.Say(new HelperEvent.LogLine("wait"));
        _host.Say(Says(TunnelState.Off));
        var start = _keeper.StartAsync(Needs, TestContext.Current.CancellationToken);
        _maySay.SetResult();
        Assert.Null(await start.InTimeAsync());
        await _keeper.DisposeAsync();

        Assert.Empty(_posted);
    }

    [Fact]
    public async Task The_end_that_was_wanted_is_no_loss()
    {
        Assert.Null(await _keeper.StartAsync(Needs, TestContext.Current.CancellationToken));
        _host.Say(new HelperEvent.LogLine("wait"));
        _host.Say(Says(TunnelState.Running));
        var end = _keeper.EndAsync(keepBlock: false);
        _maySay.SetResult();
        await end.InTimeAsync();
        await _keeper.DisposeAsync();

        Assert.Empty(_posted);
    }

    [Fact]
    public async Task A_line_that_cannot_be_written_does_not_make_it_deaf()
    {
        Assert.Null(await _keeper.StartAsync(Needs, TestContext.Current.CancellationToken));
        _host.Say(new HelperEvent.LogLine("break"));
        _host.Say(Says(TunnelState.Off));
        await _keeper.DisposeAsync();

        Assert.IsType<RunEvent.TunnelLost>(Assert.Single(_posted));
    }

    /// <summary>The page of the test came through, and right then the tunnel was gone. That was called connected for a moment.</summary>
    [Fact]
    public async Task A_tunnel_that_has_ended_during_a_look_does_not_carry_whatever_was_seen()
    {
        Assert.Null(await _keeper.StartAsync(Needs, TestContext.Current.CancellationToken));
        _host.Say(new HelperEvent.LogLine("wait"));
        _host.Say(Says(TunnelState.Off));
        var look = _keeper.CheckAsync(TestContext.Current.CancellationToken);
        _maySay.SetResult();

        Assert.Equal(ReasonCode.TunnelStopped, (await look.InTimeAsync())?.Code);

        // The next one has nothing to do with that.
        Assert.Null(await _keeper.StartAsync(Needs with { Request = Needs.Request with { Block = true } }, TestContext.Current.CancellationToken));
        Assert.Null(await _keeper.CheckAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>The program had ended before, so whoever looks was waiting for it.</summary>
    [Fact]
    public async Task What_happened_to_an_earlier_tunnel_does_not_count_for_a_look_at_the_next_one()
    {
        Assert.Null(await _keeper.StartAsync(Needs, TestContext.Current.CancellationToken));
        _host.Say(new HelperEvent.CoreExited(7, CoreProblem.Unknown));
        var look = _keeper.CheckAsync(TestContext.Current.CancellationToken);
        _host.Say(Says(TunnelState.Off));
        Assert.Equal(ReasonCode.TunnelStopped, (await look)?.Code);

        Assert.Null(await _keeper.StartAsync(Needs with { Request = Needs.Request with { Block = true } }, TestContext.Current.CancellationToken));
        Assert.Null(await _keeper.CheckAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_end_of_the_helper_comes_after_what_it_has_said_and_counts_once()
    {
        await _keeper.AskPermissionAsync(TestContext.Current.CancellationToken);
        Assert.Null(await _keeper.StartAsync(Needs, TestContext.Current.CancellationToken));
        Assert.True(_keeper.HasPermission);
        _host.Say(new HelperEvent.LogLine("wait"));
        _host.Say(new HelperEvent.CoreExited(7, CoreProblem.Unknown));
        _host.Lose(HasEnded);

        Assert.False(_keeper.HasPermission);
        Assert.Empty(_posted);
        _host.Lose(HasEnded);
        _maySay.SetResult();
        await _keeper.DisposeAsync();
        Assert.Equal([new RunEvent.TunnelAway(), new RunEvent.TunnelLost(HasEnded)], _posted);
    }

    /// <summary>The app ends it, or the user has gone back to the browser alone long ago.</summary>
    [Fact]
    public async Task The_end_of_a_helper_without_a_tunnel_is_no_loss()
    {
        await _keeper.AskPermissionAsync(TestContext.Current.CancellationToken);
        Assert.Null(await _keeper.StartAsync(Needs, TestContext.Current.CancellationToken));
        await _keeper.EndAsync(keepBlock: false);
        _host.Lose(HasEnded);
        await _keeper.DisposeAsync();

        Assert.Empty(_posted);
        Assert.False(_keeper.HasPermission);
    }

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.Off, false, TorOnlyState.Off));

    private static RoutingPlan Plan(TunnelNeeds needs)
    {
        var tor = new IPEndPoint(IPAddress.Loopback, 9050);
        return new RoutingPlan(
            TrafficPath.Tor, tor, null, [], [], [], needs.WithSnowflake, [], new NamePlan(tor, needs.EndingsAtHome, needs.EngineNames), new TunnelCheck("check.example", 443, "check"),
            true, 0, needs.Request.Expert.Tunnel);
    }
}
