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
        await EngineBench.UntilAsync(() => session.ReadRouteAsync(Cancel).Result != before);
    }

    [Fact]
    public async Task A_new_route_for_one_program_leaves_all_others_alone()
    {
        var session = await Bench.ConnectedAsync(Site);
        using var one = await ConnectedAsync("token one");
        using var again = await ConnectedAsync("token one");
        using var other = await ConnectedAsync("token two");
        Assert.Null(await session.TakeNewRouteOfAsync("token one", Cancel));
        Assert.Empty(await one.ReadToEndAsync());
        Assert.Empty(await again.ReadToEndAsync());
        Assert.Equal("still here", await other.EchoAsync("still here"));
        Assert.Null(await session.TakeNewRouteOfAsync("token of nobody", Cancel));
        Assert.Equal(0, await Bench.AskAsync("example.org", password: "token one"));

        async Task<RawSocks> ConnectedAsync(string token)
        {
            var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Bench.Port));
            await app.ConnectToAsync("example.org", 443, "app", token);
            return app;
        }
    }

    /// <summary>Of a pair of circuits both have to go, and one of them can be gone already.</summary>
    [Fact]
    public async Task A_new_route_closes_every_circuit_of_the_program()
    {
        const string closed = "250 OK\r\n650 STATUS_CLIENT WARN BOOTSTRAP PROGRESS=100 TAG=done SUMMARY=\"x\" WARNING=\"closed\" REASON=CLOCK_SKEW\r\n";
        var session = await Bench.ConnectedAsync(Good.With(
            new ScriptedAnswer("GETINFO circuit-status", "250+circuit-status=\r\n4 BUILT $A~a SOCKS_USERNAME=\"x\" SOCKS_PASSWORD=\"mine\"\r\n5 BUILT $A~a SOCKS_PASSWORD=\"other\"\r\n6 LAUNCHED SOCKS_PASSWORD=\"mine\"\r\n.\r\n250 OK\r\n"),
            new ScriptedAnswer("CLOSECIRCUIT 4", "552 Unknown circuit \"4\"\r\n"),
            new ScriptedAnswer("CLOSECIRCUIT 5", "", ThenClose: true),
            new ScriptedAnswer("CLOSECIRCUIT 6", closed)));
        Assert.Null(await session.TakeNewRouteOfAsync("mine", Cancel));
        Assert.Equal("closed", (await EngineBench.ReachesAsync(session, 100, withProblem: true)).Problem!.Detail);
    }

    /// <summary>The tunnel is started again, so everything that was open is dead.</summary>
    [Fact]
    public async Task A_pause_closes_what_was_open_and_then_Tor_goes_on()
    {
        var session = await Bench.ConnectedAsync(Site);
        using var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Bench.Port));
        await app.ConnectToAsync("example.org", 443, "browser", "x");
        Assert.Null(await session.SetNetworkAsync(enabled: false, Cancel));
        Assert.Empty(await app.ReadToEndAsync());
        Assert.Null(await session.SetNetworkAsync(enabled: true, Cancel));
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
