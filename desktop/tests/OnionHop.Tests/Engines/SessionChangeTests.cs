using System.Net;
using FakeTor.Scripts;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>Everything else that changes while Tor runs.</summary>
public sealed class SessionChangeTests : SessionTests
{
    [Fact]
    public async Task A_new_route_goes_over_another_circuit()
    {
        var session = await Bench.ConnectedAsync(Site);
        var before = await RouteOfCheckAsync(session, "1");
        Assert.Null(await session.TakeNewRouteAsync(Cancel));
        Assert.Equal(0, await Bench.AskAsync("example.org", password: "1"));
        await ClassicTorEngineTests.UntilAsync(() => session.ReadRouteAsync(Cancel).Result != before);
    }

    /// <summary>The tunnel was started again, so everything that was open is dead.</summary>
    [Fact]
    public async Task Connecting_again_closes_what_was_open_and_goes_on()
    {
        var session = await Bench.ConnectedAsync(Site);
        using var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Bench.Port));
        await app.ConnectToAsync("example.org", 443, "browser", "x");
        Assert.Null(await session.ConnectAgainAsync(Cancel));
        Assert.Empty(await app.ReadToEndAsync());
        Assert.Equal(0, await Bench.AskAsync("example.org"));
    }

    /// <summary>A Tor that stays switched off looks connected and carries nothing.</summary>
    [Fact]
    public async Task Tor_is_switched_on_again_also_after_a_cancel()
    {
        var session = await Bench.ConnectedAsync(Site);
        using var user = new CancellationTokenSource();
        var again = session.ConnectAgainAsync(user.Token);
        await user.CancelAsync();
        Assert.Null(await again);
        Assert.Equal(0, await Bench.AskAsync("example.org"));
    }

    [Fact]
    public async Task Other_bridges_are_taken_while_Tor_runs()
    {
        var bridges = Starts.Direct(Bench.Port).With(Starts.Obfs4);
        var session = await Bench.ConnectedAsync(ReadyScripts.GoodBridgeStart, bridges);
        Assert.Null(await session.ChangeBridgesAsync([Starts.WebTunnel, Starts.Snowflake], Cancel));
        Assert.Equal(ReasonCode.NoBridges, (await session.ChangeBridgesAsync([], Cancel))!.Code);
        var dnstt = new BridgeLine(Transport.Dnstt, "192.0.2.5", 80, Starts.Print, []);
        Assert.Equal(ReasonCode.TransportDidNotStart, (await session.ChangeBridgesAsync([dnstt], Cancel))!.Code);
        await session.DisposeAsync();

        var refusing = ReadyScripts.GoodBridgeStart.With(new ScriptedAnswer(
            $"SETCONF Bridge=\"{Starts.WebTunnel.Raw}\" Bridge=\"{Starts.Snowflake.Raw}\"", "513 Unacceptable option value: Bad front.example.org\r\n"));
        session = await Bench.ConnectedAsync(refusing, bridges);
        Assert.Equal(new Reason(ReasonCode.ConfigRefused, "Unacceptable option value: Bad [hidden]"), await session.ChangeBridgesAsync([Starts.WebTunnel, Starts.Snowflake], Cancel));
    }

    /// <summary>Going out without bridges, or back to them, needs a new start. Tor would leak or fail without a word.</summary>
    [Fact]
    public async Task A_direct_Tor_takes_no_bridges()
    {
        var session = await Bench.ConnectedAsync(Good);
        Assert.Equal(ReasonCode.NoBridges, (await session.ChangeBridgesAsync([Starts.Obfs4], Cancel))!.Code);
    }

    /// <summary>Whoever stops waiting must not stop it for others (3.x shared one check and one cancel).</summary>
    [Fact]
    public async Task One_caller_that_cancels_does_not_disturb_the_others()
    {
        await UseClockAsync();
        var session = await Bench.ConnectedAsync(Good.With(new ScriptedAnswer("SIGNAL NEWNYM", "")));
        using var user = new CancellationTokenSource();
        var stuck = session.TakeNewRouteAsync(user.Token);
        var other = session.TakeNewRouteAsync(Cancel);
        await user.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stuck);
        Assert.False(other.IsCompleted);
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "Tor does not answer"), await Clock.RunUntilAsync(other));
    }
}
