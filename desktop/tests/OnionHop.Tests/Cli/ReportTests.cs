using System.Collections.Immutable;
using System.Net;
using OnionHop.Cli;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Cli;

/// <summary>Only snapshots go in, so everything can be shown that today's connection does not do yet.</summary>
public sealed class ReportTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly ExitInfo Exit = new(IPAddress.Parse("192.0.2.7"), "NL");
    private static readonly LocalPorts Ports = new(9050, 9080, []);

    [Fact]
    public void A_connect_is_told_step_by_step_without_repeating_itself()
    {
        var first = Try(1, new Way(Transport.Obfs4, BridgeOrigin.Known));
        var failed = first with { Result = AttemptResult.Failed, Elapsed = TimeSpan.FromSeconds(30.4), Reason = new Reason(ReasonCode.NoConnectionToBridge) };
        var second = Try(2, new Way(Transport.Snowflake, BridgeOrigin.TorForCountry, ViaAmpCache: true)) with { StartedAt = Noon.AddSeconds(31) };
        var works = second with { Result = AttemptResult.Works, Percent = 100, Reached = BootstrapStage.Done };
        Assert.Equal(
            """
            Preparing Tor...
            Looking for bridges...
            [1/3] obfs4
              5 percent, waiting for an answer
            obfs4 did not work after 30 s: No bridge or relay could be reached. This network may block them.
            [2/3] snowflake through the AMP cache
            Checking whether data comes through Tor...
            Connected via snowflake through the AMP cache after 71 s.  IP still being looked up   SOCKS 127.0.0.1:9050   HTTP 127.0.0.1:9080
            Shared with your network: SOCKS 192.168.4.1:9050. Anyone who can reach it can use it.
            Tor exit IP: 192.0.2.7
            Disconnected.
            """.ReplaceLineEndings("\n"),
            Told(
                Of(new ConnectionState.Preparing(PrepareStep.Files)),
                Of(new ConnectionState.Preparing(PrepareStep.Bridges)),
                Of(new ConnectionState.Connecting(first, 3), first),
                Of(new ConnectionState.Connecting(Up(first, 5), 3), Up(first, 5)),
                Of(new ConnectionState.Connecting(Up(first, 7), 3), Up(first, 7)),
                Of(new ConnectionState.Connecting(second, 3), failed, second),
                Of(new ConnectionState.Checking(works), failed, works),
                Of(new ConnectionState.Checking(works with { Elapsed = TimeSpan.FromSeconds(1) }), failed, works),
                Standing(null, failed, works),
                Standing(Exit, failed, works),
                Standing(Exit, failed, works) with { Traffic = new TrafficCount(1, 2) },
                Of(new ConnectionState.Disconnecting(), failed, works),
                Of(new ConnectionState.Off())));
    }

    [Fact]
    public void What_goes_wrong_later_is_a_problem()
    {
        var stands = Standing(Exit);
        Assert.Equal(
            """
            ! The connection was lost and is being made again. Tor ended by itself.
            ! There is no internet right now. OnionHop goes on when it is back.
            Connected via direct.  IP 192.0.2.7   SOCKS 127.0.0.1:9050   HTTP 127.0.0.1:9080
            ! Another program has changed the proxy of the system. Programs that use it do not go through Tor any more. Tor is at SOCKS 127.0.0.1:9050   HTTP 127.0.0.1:9080
            ! The chosen exit relay is gone, so another one is used until it is back.
            ! Some rules for sites do nothing now, because their lists are missing or broken: geoip-de. OnionHop loads them through Tor. They count from the next connect on.
            ! It is not certain that everything goes through the tunnel.
            ! Nothing goes through the tunnel.
            Programs go through the tunnel again.
            ! Not connected. The tunnel ended by itself.
            """.ReplaceLineEndings("\n"),
            Told(
                stands,
                stands with { State = new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, null) },
                stands with { State = new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, Noon) },
                stands with { State = new ConnectionState.NoInternet(Noon) },
                stands,
                stands with { SystemProxyOn = false, Notices = ConnectionNotices.SystemProxyTakenAway },
                stands with { SystemProxyOn = false, Notices = ConnectionNotices.SystemProxyTakenAway, Traffic = new TrafficCount(1, 1) },
                stands with { Notices = ConnectionNotices.OtherExit },
                stands with { ListsLeftOut = ["geoip-de"] },
                stands with { Tunnel = TunnelCarrying.NotSure },
                stands with { Tunnel = TunnelCarrying.No },
                stands with { Tunnel = TunnelCarrying.No, Traffic = new TrafficCount(1, 1) },
                stands with { Tunnel = TunnelCarrying.Yes },
                stands with { Tunnel = TunnelCarrying.Yes, Traffic = new TrafficCount(1, 1) },
                Of(new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.TunnelStopped))))).Split('\n').Skip(1).Aggregate((a, b) => $"{a}\n{b}"));
    }

    /// <summary>The block is not said to stand before all of it does, and what follows from it is said each time.</summary>
    [Fact]
    public void The_block_is_told_from_the_first_moment_until_the_user_lifts_it()
    {
        var waits = Of(new ConnectionState.Preparing(PrepareStep.Files)) with { TrafficBlocked = true };
        var hole = waits with { TrafficBlocked = false, Notices = ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged };
        var failed = Of(new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.TunnelStopped)))) with { TrafficBlocked = true };
        Assert.Equal(
            """
            The block stands: nothing reaches the internet past the tunnel.
            Preparing Tor...
            ! A part of the block is missing, so something may get out past Tor.
            ! A part of the block was missing. It is whole again, but something may have got out past Tor until then.
            ! Not connected. The tunnel ended by itself.
            ! The block stays, so that nothing gets out past Tor by surprise. This computer has no internet. The command disconnect lifts it.
            The block is lifted.
            The connection is over.
            """.ReplaceLineEndings("\n"),
            Told(waits, hole, waits with { Notices = ConnectionNotices.BlockWasDamaged }, failed, Of(new ConnectionState.Off())));

        var some = failed with { BlocksOnlyApps = true };
        Assert.Contains("! The block stays, so that nothing gets out past Tor by surprise. The chosen programs have no internet, and no program can look up websites. The command disconnect lifts it.", Told(some), StringComparison.Ordinal);
        Assert.StartsWith("The block stands: the chosen programs get out only through the tunnel.\n", Told(some), StringComparison.Ordinal);
        Assert.Contains("  Block       : on, for the chosen programs", TextReport.Dashboard(some, Noon));
        Assert.DoesNotContain(TextReport.Dashboard(hole, Noon), line => line.StartsWith("  Block", StringComparison.Ordinal));
    }

    /// <summary>It is known before the first data comes. A connection that is made again says nothing new.</summary>
    [Fact]
    public void Every_notice_is_said_once_and_stays_in_the_status() => Assert.All(Enum.GetValues<ConnectionNotices>().Where(notice => notice != ConnectionNotices.None), notice =>
    {
        var stands = Standing(Exit) with { Notices = notice };
        var again = stands with { State = new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, null) };
        var early = stands with { State = new ConnectionState.Checking(Try(1, Way.Direct)) };
        var said = TextReport.News(Snapshot.Off with { Notices = ConnectionNotices.None }, early).Single(line => line.IsProblem).Text;
        Assert.Equal(2, Told(early, stands, again, stands).Split(said).Length);
        Assert.Contains(TextReport.Dashboard(stands, Noon), line => line == $"  Attention   : {said}");
    });

    /// <summary>With another country at every page, any address here would be wrong half of the time.</summary>
    [Fact]
    public void An_engine_that_does_not_tell_its_exit_is_said_once()
    {
        var quiet = Standing(null) with { Route = RouteInfo.Unknown with { Knowledge = RouteKnowledge.EngineDoesNotTell } };
        Assert.Equal(2, Told(Standing(null), quiet, quiet with { Traffic = new TrafficCount(1, 1) }).Split("ArtiHop does not tell where it comes out").Length);
    }

    [Fact]
    public void Status_shows_all_that_is_known()
    {
        var now = Standing(Exit) with { Traffic = new TrafficCount(12_345_678, 999), CleanUpNeeded = true, Ports = Ports with { Shared = [new IPEndPoint(IPAddress.Parse("192.168.4.1"), 9050)] } };
        Assert.Equal(
            """
              State       : Connected
              Way         : direct
              Public IP   : 192.0.2.7 (NL)
              SOCKS       : 127.0.0.1:9050
              HTTP        : 127.0.0.1:9080
              LAN         : 192.168.4.1:9050
              System proxy: on
              Uptime      : 26:03:04
              Traffic     : down 12.3 MB   up 999 B
              Attention   : The proxy of the system could not be put back, so your browser may have no connection. Type disconnect to try it again.
            """.ReplaceLineEndings("\n"),
            string.Join('\n', TextReport.Dashboard(now, Noon.AddSeconds(71).Add(new TimeSpan(1, 2, 3, 4)))));
        Assert.Equal(
            ["on", "nothing goes through it right now", "it is not certain that everything goes through it"],
            new[] { TunnelCarrying.Yes, TunnelCarrying.No, TunnelCarrying.NotSure }.Select(seen => TextReport.Dashboard(now with { Tunnel = seen }, Noon).Single(line => line.StartsWith("  Tunnel", StringComparison.Ordinal))[16..]));
        Assert.Contains("To take it away OnionHop needs the rights of an administrator. Type disconnect", string.Join('\n', TextReport.Dashboard(now with { RepairNeeded = true }, Noon)), StringComparison.Ordinal);
        Assert.Equal("Connected   IP 192.0.2.7 (NL)   down 12.3 MB   up 999 B", TextReport.Short(now));
        Assert.Equal("Disconnected   IP --", TextReport.Short(Snapshot.Off));
        Assert.Contains("  Reason      : The clock", string.Join('\n', TextReport.Dashboard(Of(new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.ClockWrong)))), Noon)), StringComparison.Ordinal);
    }

    /// <summary>Scripts compare the words and read the port as a number. Nothing may change there.</summary>
    [Fact]
    public void Json_has_the_fields_and_words_of_3_13()
    {
        const string end = "\"reason\":null}";
        Assert.Equal("""{"connected":false,"status":"Disconnected","ip":"--","socks":9050,"lan":false,""" + end, JsonReport.Line(Snapshot.Off));
        Assert.Equal("""{"connected":true,"status":"Connected","ip":"192.0.2.7","socks":9150,"lan":true,""" + end, JsonReport.Line(Standing(Exit) with { Ports = new LocalPorts(9150, null, [new IPEndPoint(IPAddress.Any, 9150)]) }));
        Assert.Equal("""{"connected":true,"status":"Connected","ip":"--","socks":9050,"lan":false,""" + end, JsonReport.Line(Standing(null) with { Ports = Ports }));
        Assert.Equal(
            """{"connected":false,"status":"Disconnected","ip":"--","socks":9050,"lan":false,"reason":"PortBusy"}""",
            JsonReport.Line(Of(new ConnectionState.Failed(FailureReport.Of(new Reason(ReasonCode.PortBusy, "9050"))))));

        // The ports are gone soon, so nobody else can reach them any more.
        var shared = Ports with { Shared = [new IPEndPoint(IPAddress.Any, 9050)] };
        Assert.Contains("\"lan\":false", JsonReport.Line(Of(new ConnectionState.Disconnecting()) with { Ports = shared }), StringComparison.Ordinal);
        Assert.EndsWith("\"reason\":\"EngineStopped\"}", JsonReport.Line(Of(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, null))), StringComparison.Ordinal);

        ConnectionState[] onTheWay =
        [
            new ConnectionState.NeedsPermission(), new ConnectionState.Preparing(PrepareStep.Files), new ConnectionState.Connecting(Try(1, Way.Direct), 1), new ConnectionState.Checking(Try(1, Way.Direct)),
            new ConnectionState.Reconnecting(new Reason(ReasonCode.NoTraffic), null, null), new ConnectionState.NoInternet(Noon),
        ];
        Assert.All(onTheWay, state => Assert.StartsWith("""{"connected":false,"status":"Connecting...",""", JsonReport.Line(Of(state)), StringComparison.Ordinal));
        Assert.Contains("\"Disconnecting...\"", JsonReport.Line(Of(new ConnectionState.Disconnecting())), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_reason_has_a_sentence_of_its_own()
    {
        var sentences = Enum.GetValues<ReasonCode>().Select(code => Sentences.Of(new Reason(code))).ToList();
        Assert.Equal(sentences.Distinct(), sentences);
        Assert.All(sentences, sentence => Assert.EndsWith(".", sentence, StringComparison.Ordinal));
        Assert.EndsWith("With --entry auto Tor chooses one.", Sentences.Of(new Reason(ReasonCode.PinnedFirstRelayUnavailable)), StringComparison.Ordinal);
        Assert.EndsWith("or use --mode proxy, which needs no rights.", Sentences.Of(new Reason(ReasonCode.NoRightsHere)), StringComparison.Ordinal);
        Assert.Equal("Another program uses the port. (9050)", Sentences.Of(new Reason(ReasonCode.PortBusy, "9050")));
        Assert.EndsWith("wants a login.", Sentences.Of(new Reason(ReasonCode.NothingGetsOut, "NoConnectionToBridge (Stopped at 5 percent)")), StringComparison.Ordinal);
        Assert.Equal("Tor has no exit in this country right now. With auto instead of a country Tor chooses one. (DE)", Sentences.Of(new Reason(ReasonCode.CountryHasNoExit, "DE")));
    }

    [Fact]
    public void Every_choice_that_does_not_count_has_a_sentence()
    {
        var sentences = Enum.GetValues<WhyUnused>().Select(why => Sentences.Of(new UnusedSetting(SettingsRegistry.Fronts, why))).ToList();
        Assert.Equal(sentences.Distinct(), sentences);
    }

    [Fact]
    public void A_scan_beside_a_running_tunnel_says_which_bridges_it_could_not_test()
    {
        var report = new BridgeTestReport([new TestedBridge(Sample.Line(Sample.Obfs4(1)), TestAnswer.Works, 80), new TestedBridge(Sample.Line(Sample.WebTunnel(2)), TestAnswer.NotAsked)], [], null);
        Assert.Equal("Could not be tested: 1.", TextReport.Scan(report, "own bridges").Last());
        Assert.Equal("Some bridges behind a website cannot be tested while a tunnel or VPN runs. Stop it, then scan again.", TextReport.Scan(report with { HasNamesInTunnel = true }, "own bridges").Last());
    }

    [Fact]
    public void Every_way_has_a_name()
    {
        var names = Enum.GetValues<Transport>().Select(kind => Sentences.Of(new Way(kind, BridgeOrigin.Known))).ToList();
        Assert.DoesNotContain(names, string.IsNullOrEmpty);
        Assert.Equal("obfs4 (your own)", Sentences.Of(new Way(Transport.Obfs4, BridgeOrigin.Own)));
    }

    private static Attempt Try(int number, Way way) => new(number, way, AttemptOrigin.General, Noon, TimeSpan.Zero, 0, BootstrapStage.NotStarted, 0, 0, AttemptResult.Running, null);

    private static Attempt Up(Attempt attempt, int percent) => attempt with { Percent = percent, Reached = BootstrapStages.Of(percent) };

    private static Snapshot Of(ConnectionState state, params ImmutableArray<Attempt> attempts) => Snapshot.Off with { State = state, Attempts = attempts, Coverage = new Coverage.Browser() };

    private static Snapshot Standing(ExitInfo? exit, params ImmutableArray<Attempt> attempts) =>
        Of(new ConnectionState.Connected(Noon.AddSeconds(71), attempts.IsEmpty ? Way.Direct : attempts[^1].Way, exit), attempts) with
        {
            SystemProxyOn = true,
            Ports = attempts.IsEmpty ? Ports : Ports with { Shared = [new IPEndPoint(IPAddress.Parse("192.168.4.1"), 9050)] },
        };

    /// <summary>What is written when these come one after the other. Problems have a mark.</summary>
    private static string Told(params Snapshot[] shots) =>
        string.Join('\n', shots.Prepend(Snapshot.Off).Zip(shots, TextReport.News).SelectMany(lines => lines).Select(line => line.IsProblem ? $"! {line.Text}" : line.Text));
}
