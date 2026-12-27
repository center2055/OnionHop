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
    private static readonly TunnelNeeds Needs = new(ConnectionBench.Whole, new EngineFolders("engines"), [], WithSnowflake: false, SearchDomain: null);

    private readonly FakeTunnelHost _host = new(new CallLog());
    private readonly ConcurrentQueue<RunEvent> _posted = new();
    private readonly TaskCompletionSource _maySay = new();
    private readonly TunnelKeeper _keeper;

    public TunnelKeeperTests() => _keeper = new TunnelKeeper(
        new TunnelParts(_host, Plan, (_, _) => Task.FromResult(TunnelCarrying.Yes)),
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
        Assert.Null(await start);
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
        await end;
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

    private static HelperEvent.StateChanged Says(TunnelState tunnel) => new(new HelperState(tunnel, BlockState.Off, false));

    private static RoutingPlan Plan(TunnelNeeds needs)
    {
        var tor = new IPEndPoint(IPAddress.Loopback, 9050);
        return new RoutingPlan(
            TrafficPath.Tor, tor, null, [], [], [], needs.WithSnowflake, [], new NamePlan(tor, [], needs.EngineNames), new TunnelCheck("check.example", 443, "check"),
            true, 0, needs.Request.Expert.Tunnel);
    }
}
