using System.Net;
using FakeTor.Scripts;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>What a running Tor tells and how it ends.</summary>
public sealed class TorSessionTests : SessionTests
{
    [Fact]
    public async Task A_wrongClock_is_told_as_the_problem()
    {
        var progress = await EngineBench.ReachesAsync(await Bench.StartAsync(ReadyScripts.ClockWrong), 14, withProblem: true);
        Assert.Equal(ReasonCode.ClockWrong, progress.Problem!.Code);
    }

    /// <summary>The reason is shown and gets into reports.</summary>
    [Fact]
    public async Task What_Tor_complains_about_names_no_bridge_98()
    {
        var script = ReadyScripts.StuckAt10.Then(new ControlEvent("STATUS_CLIENT", "WARN BOOTSTRAP PROGRESS=14 TAG=handshake SUMMARY=\"x\" WARNING=\"Clock skew 9 from 192.0.2.10:443\" REASON=CLOCK_SKEW"));
        var session = await Bench.StartAsync(script, Starts.Direct(Bench.Port).With(Starts.Obfs4));
        Assert.Equal("Clock skew 9 from [ip]", (await EngineBench.ReachesAsync(session, 14, withProblem: true)).Problem!.Detail);
    }

    /// <summary>So the check of the tunnel can say whether its request has arrived. A login of a browser is none of the tunnel.</summary>
    [Fact]
    public async Task The_requests_of_a_login_of_the_tunnel_are_counted()
    {
        const string more = " SOURCE_ADDR=127.0.0.1:50000 PURPOSE=USER CLIENT_PROTOCOL=SOCKS5";
        var script = ReadyScripts.StuckAt10.Then(
            new ControlEvent("STREAM", "7 NEW 0 site.example:443 SOCKS_USERNAME=\"<torS0X>0\" SOCKS_PASSWORD=\"mine\"" + more),
            new ControlEvent("STREAM", "7 SENTCONNECT 3 site.example:443 SOCKS_USERNAME=\"<torS0X>0\" SOCKS_PASSWORD=\"mine\"" + more),
            new ControlEvent("STREAM", "8 NEW 0 site.example:443 SOCKS_USERNAME=\"site\" SOCKS_PASSWORD=\"mine\"" + more),
            new ControlEvent("STREAM", "9 NEW 0 site.example:443 SOCKS_USERNAME=\"<torS0X>0\" SOCKS_PASSWORD=\"other\"" + more),
            new ControlEvent("STREAM", "10 NEW 0 site.example:443 SOCKS_USERNAME=\"<torS0X>0\" SOCKS_PASSWORD=\"mine\"" + more),
            new ControlEvent("STATUS_CLIENT", "NOTICE BOOTSTRAP PROGRESS=15 TAG=handshake_done SUMMARY=\"x\""));
        var session = await Bench.StartAsync(script);
        await EngineBench.ReachesAsync(session, 15);

        Assert.Equal((2, 1, 0), (session.CountRequestsOf("mine"), session.CountRequestsOf("other"), session.CountRequestsOf("nobody")));
    }

    [Fact]
    public async Task A_complaint_stays_until_Tor_gets_further()
    {
        const string stuck = "WARN BOOTSTRAP PROGRESS=14 TAG=handshake SUMMARY=\"x\" WARNING=\"x\" REASON=";
        var script = ReadyScripts.StuckAt10.Then(
            new ControlEvent("STATUS_CLIENT", stuck + "CLOCK_SKEW"), new ControlEvent("STATUS_CLIENT", stuck + "TIMEOUT"),
            new ControlEvent("STATUS_CLIENT", "NOTICE BOOTSTRAP PROGRESS=15 TAG=handshake_done SUMMARY=\"x\""));
        var seen = new List<BootstrapProgress>();
        await foreach (var progress in (await Bench.StartAsync(script)).Progress.WithCancellation(Cancel))
        {
            seen.Add(progress);
            if (progress.Percent == 15) break;
        }

        Assert.Equal(ReasonCode.ClockWrong, seen[^2].Problem?.Code);
        Assert.Null(seen[^1].Problem);
    }

    /// <summary>At 2 percent the bridge program runs and the bridges are dead. 3.x blamed the program (#89), or one dead bridge (#44).</summary>
    [Fact]
    public async Task Dead_bridges_are_not_the_fault_of_the_bridge_program_89_44()
    {
        var script = ReadyScripts.BridgeRefused.Then(new Pause(TimeSpan.FromMilliseconds(100)), new Crash(1));
        var session = await Bench.StartAsync(script, Starts.Direct(Bench.Port).With(Starts.Obfs4));
        var all = await session.Progress.ToListAsync(Cancel);
        Assert.Equal(new BootstrapProgress(2), all[^1]);
        Assert.Equal(ReasonCode.NoConnectionToBridge, BootstrapStages.Of(2).WhenStuck());
    }

    [Fact]
    public async Task A_complaint_is_forgotten_when_Tor_gets_further()
    {
        var session = await Bench.StartAsync(ReadyScripts.ClockWrong.Then(new Phase("handshake_done")));
        await EngineBench.ReachesAsync(session, 14, withProblem: true);
        Assert.Equal(new BootstrapProgress(15), await EngineBench.ReachesAsync(session, 15));
    }

    [Fact]
    public async Task A_Tor_that_dies_later_says_with_which_code()
    {
        var session = await Bench.ConnectedAsync(Good.Then(new Pause(TimeSpan.FromMilliseconds(100)), new Crash(7)));
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "It ended with code 7"), await session.Exited.InTimeAsync());
        Assert.Null(await session.ReadTrafficAsync(Cancel));
        Assert.Equal(ReasonCode.EngineStopped, (await session.TakeNewRouteAsync(Cancel))!.Code);
        Assert.Equal(ReasonCode.EngineStopped, (await session.ChangeExitAsync(new RelayPin.Country("de"), Cancel))!.Code);
        Assert.Equal(RouteInfo.Unknown, await session.ReadRouteAsync(Cancel));
    }

    [Fact]
    public async Task The_route_is_that_of_a_browser()
    {
        var session = await Bench.ConnectedAsync(Site);
        Assert.Equal(0, await Bench.AskAsync("example.org", password: "token of a program"));
        Assert.Equal(RouteInfo.Unknown, await session.ReadRouteAsync(Cancel));

        var route = await RouteOfPageAsync(session);
        Assert.False(route.FirstIsBridge);
        Assert.StartsWith("guard", route.First!.Name, StringComparison.Ordinal);
        Assert.StartsWith("middle", route.Middle!.Name, StringComparison.Ordinal);
        Assert.StartsWith("exit", route.Exit!.Name, StringComparison.Ordinal);
        Assert.Equal(Good.Relays.Single(relay => relay.Nickname == route.Exit.Name).Country.ToUpperInvariant(), route.Exit.Country);
    }

    /// <summary>Its name must not get onto a screenshot.</summary>
    [Fact]
    public async Task Of_a_bridge_the_route_tells_only_that_it_is_one()
    {
        var script = WithSite(ReadyScripts.GoodBridgeStart);
        var route = await RouteOfPageAsync(await Bench.ConnectedAsync(script, Starts.Direct(Bench.Port).With(Starts.Obfs4)));
        Assert.True(route.FirstIsBridge);
        Assert.Null(route.First);
        Assert.NotNull(route.Exit!.Country);
        Assert.True(route.IsThrough(Starts.Obfs4));
    }

    /// <summary>The page Bridges puts the one in use on top (#56, #69).</summary>
    [Fact]
    public void Whoever_has_the_line_of_the_bridge_can_ask_whether_it_is_the_one_in_use_56_69()
    {
        var route = new RouteInfo(RouteKnowledge.Known, null, FirstIsBridge: true, null, null);
        var through = route.Through(Starts.Obfs4.Fingerprint!.ToLowerInvariant());

        Assert.True(through.IsThrough(Starts.Obfs4));
        Assert.False(route.IsThrough(Starts.Obfs4));
        Assert.False(route.Through(new string('A', 40)).IsThrough(Starts.Obfs4));
        Assert.DoesNotContain(Starts.Obfs4.Fingerprint!, $"{through}", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>3.x opened a new connection to Tor every second for this. Here it is the one that is always there.</summary>
    [Fact]
    public async Task Traffic_is_counted_by_Tor()
    {
        var session = await Bench.ConnectedAsync(Site);
        Assert.Equal(new TrafficCount(0, 0), await session.ReadTrafficAsync(Cancel));
        using var app = await RawSocks.ConnectAsync(new IPEndPoint(IPAddress.Loopback, Bench.Port));
        await app.ConnectToAsync("example.org", 443, "browser", "x");
        await app.EchoAsync("hello");
        var count = await session.ReadTrafficAsync(Cancel);
        Assert.True(count is { Down: >= 5, Up: >= 5 }, $"{count}");
    }

    [Fact]
    public async Task Stopping_asks_first_and_is_quick()
    {
        var session = await Bench.ConnectedAsync(Good);
        await Task.WhenAll(session.DisposeAsync().AsTask(), session.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(3), Cancel);
        Assert.Contains(Bench.Log, line => line.Contains("Catching signal TERM, exiting cleanly.", StringComparison.Ordinal));
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "OnionHop has ended it"), await session.Exited.InTimeAsync());
        Assert.Equal(0, Bench.Running());
    }

    /// <summary>Then it is killed, together with its bridge program and nothing else.</summary>
    [Fact]
    public async Task A_Tor_that_does_not_stop_is_killed_with_all_its_children()
    {
        await UseClockAsync();
        var script = (ReadyScripts.GoodBridgeStart with { StartsTransports = true }).With(new ScriptedAnswer("SIGNAL HALT", "250 OK\r\n"));
        var session = await Bench.ConnectedAsync(script, Starts.Direct(Bench.Port).With(Starts.Obfs4));
        await Patience.UntilAsync(() => Bench.Running() == 2);
        var stopping = session.DisposeAsync().AsTask();
        for (var second = 0; second < 9 && await Task.WhenAny(stopping, Task.Delay(300, Cancel)) != stopping; second++) Clock.Advance(TimeSpan.FromSeconds(1));
        await stopping.InTimeAsync();
        await Patience.UntilAsync(() => Bench.Running() == 0);
    }
}
