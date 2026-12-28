using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>The numbers, new routes and other wishes while a connection stands.</summary>
public sealed class WhileConnectedTests
{
    private static readonly RelayPin Dutch = new RelayPin.Country("nl");
    private static readonly AppMatcher Browser = new(MatchKind.ExactPath, "/opt/browser");

    [Fact]
    public async Task The_page_gets_the_exit_the_relays_and_the_traffic()
    {
        await using var bench = new ConnectionBench();
        var route = new RouteInfo(RouteKnowledge.Known, new RelayHop("one", "DE"), false, new RelayHop("two", "FR"), new RelayHop("three", "NL"));
        bench.Engine.Script = session =>
        {
            (session.Route, session.Traffic) = (route, new TrafficCount(1000, 10));
            session.Report(100);
        };
        await bench.ConnectAsync();

        var shot = await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        Assert.Equal((new ExitInfo(ConnectionBench.ExitAddress, "NL"), route), (((ConnectionState.Connected)shot.State).Exit, shot.Route));
        bench.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new TrafficCount(1000, 10), (await bench.UntilAsync(shot => shot.Traffic is not null)).Traffic);
    }

    /// <summary>Before Tor is ready its list can be an old one, and after the end there is nobody to ask.</summary>
    [Fact]
    public async Task The_relays_are_asked_of_the_Tor_that_is_connected_and_only_of_that_one()
    {
        await using var bench = new ConnectionBench();
        var list = new RelayList(bench.Time.GetUtcNow(), [new Relay(new string('A', 40), "one", "SE", 1000, CanBeExit: true, CanBeFirst: false)]);
        bench.Engine.Script = session => session.Relays = list;
        Assert.Null(await bench.Service.ReadRelaysAsync(TestContext.Current.CancellationToken));

        await bench.ConnectAsync();
        await bench.Engine.Followed;
        Assert.Null(await bench.Service.ReadRelaysAsync(TestContext.Current.CancellationToken));

        bench.Engine.Session.Report(100);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected);
        Assert.Same(list, await bench.Service.ReadRelaysAsync(TestContext.Current.CancellationToken));

        await bench.Service.DisconnectAsync();
        Assert.Null(await bench.Service.ReadRelaysAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>With ArtiHop a browser can come out elsewhere, and nobody would notice that the address is a wrong one.</summary>
    [Fact]
    public async Task An_engine_that_does_not_tell_its_route_has_no_exit_to_show()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Route = new RouteInfo(RouteKnowledge.EngineDoesNotTell, null, false, null, null);
            session.Report(100);
        };
        await bench.ConnectAsync();

        var shot = await bench.UntilAsync(shot => shot.Route.Knowledge == RouteKnowledge.EngineDoesNotTell);
        await bench.RunForAsync(3);

        Assert.Null(Assert.IsType<ConnectionState.Connected>(shot.State).Exit);
        Assert.Null(Assert.IsType<ConnectionState.Connected>(bench.Service.Current.State).Exit);
    }

    /// <summary>Every ten minutes Tor takes other relays by itself. A website then sees another country, and Home has to say the same.</summary>
    [Fact]
    public async Task When_Tor_changes_the_exit_the_new_one_is_shown_soon_and_asked_for_its_address()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Route = RouteTo("one", "SE");
            session.Report(100);
        };
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "SE" });
        var asked = new TaskCompletionSource();
        bench.OnCheck = async cancel =>
        {
            await asked.Task.WaitAsync(cancel);
            return null;
        };

        bench.Engine.Session.Route = RouteTo("two", "NL");
        await bench.RunUntilAsync(shot => shot.Route.Exit?.Country == "NL", most: 9);

        // The address of before is not shown with the new country.
        Assert.Null(((ConnectionState.Connected)bench.Service.Current.State).Exit);
        asked.SetResult();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" });
        Assert.DoesNotContain("Reconnecting", bench.States);
    }

    /// <summary>The next check has to wait for some seconds then. No address is better than one that is known to be wrong.</summary>
    [Fact]
    public async Task An_exit_that_changes_again_at_once_is_not_shown_with_the_address_of_the_last_one()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        bench.Engine.Session.Route = RouteTo("one", "SE");
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "SE" });
        var checks = Checks();

        bench.Engine.Session.Route = RouteTo("two", "NL");
        var shot = await bench.RunUntilAsync(shot => shot.Route.Exit?.Country == "NL", most: 9);
        Assert.Null(((ConnectionState.Connected)shot.State).Exit);
        Assert.Equal(checks, Checks());

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" }, most: 12);
        await bench.RunForAsync(30);
        Assert.Equal(checks + 1, Checks());

        int Checks() => bench.Calls.All.Count(call => call == "check traffic");
    }

    /// <summary>A connection can go over two circuits that end at the same relay, and a program can make Tor go back and forth.</summary>
    [Theory]
    [InlineData(true, 0, 0)]
    [InlineData(false, 2, 3)]
    public async Task Relays_that_change_all_the_time_do_not_set_off_a_check_each_time(bool isSameExit, int least, int most)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        bench.Engine.Session.Route = RouteTo("same", "NL");
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "NL" });
        var before = bench.Calls.All.Count(call => call == "check traffic");

        for (var second = 0; second < 25; second++)
        {
            var route = RouteTo(isSameExit ? "same" : $"exit {second}", "NL") with { Middle = new RelayHop($"middle {second}", "FR") };
            bench.Engine.Session.Route = route;
            await bench.RunForAsync(1);
            if (isSameExit) await bench.UntilAsync(shot => shot.Route == route);
        }

        Assert.InRange(bench.Calls.All.Count(call => call == "check traffic") - before, least, most);
    }

    private static RouteInfo RouteTo(string exit, string country) =>
        new(RouteKnowledge.Known, new RelayHop("guard", "DE"), false, new RelayHop("middle", "FR"), new RelayHop(exit, country));

    [Fact]
    public async Task The_traffic_is_told_at_most_once_a_second()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        var before = bench.Shown.Length;
        for (var step = 1; step <= 40; step++)
        {
            bench.Engine.Session.Traffic = new TrafficCount(step, step);
            bench.Time.Advance(TimeSpan.FromSeconds(0.25));
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        await bench.UntilAsync(shot => shot.Traffic is { Down: >= 36 });
        Assert.InRange(bench.Shown.Length - before, 2, 10);
    }

    [Fact]
    public async Task A_new_route_shows_its_own_exit_and_a_late_answer_about_the_old_one_does_not_count() // (#89)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        var (asked, isOver) = (new TaskCompletionSource(), false);
        bench.OnCheck = async cancel =>
        {
            using var over = cancel.Register(() => isOver = true);
            asked.TrySetResult();
            return await ConnectionBench.HangAsync(cancel);
        };

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());
        await asked.Task;
        Assert.Null(((ConnectionState.Connected)bench.Service.Current.State).Exit);
        bench.OnCheck = _ =>
        {
            Assert.True(isOver);
            return Task.FromResult<Reason?>(null);
        };
        bench.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        Assert.Equal(2, bench.Calls.All.Count(call => call == "take a new route"));
        Assert.Single(bench.Engine.Starts);
    }

    [Fact]
    public async Task All_buttons_share_one_limit_of_ten_seconds_also_after_a_reconnect() // (3.13)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());
        bench.Time.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(new NewRouteResult.TooSoon(TimeSpan.FromSeconds(6)), await bench.Service.NewRouteAsync());

        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);

        Assert.Equal(new NewRouteResult.TooSoon(TimeSpan.FromSeconds(6)), await bench.Service.NewRouteAsync());
        bench.Time.Advance(TimeSpan.FromSeconds(6));
        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());
    }

    [Fact]
    public async Task A_new_route_that_the_engine_refuses_does_not_start_the_ten_seconds()
    {
        await using var bench = new ConnectionBench();
        Assert.IsType<NewRouteResult.NotConnected>(await bench.Service.NewRouteAsync());
        await bench.ConnectedAsync();
        bench.Engine.Session.AnswerToOtherChanges = new Reason(ReasonCode.EngineStopped);
        Assert.Equal(new NewRouteResult.NotPossible(bench.Engine.Session.AnswerToOtherChanges), await bench.Service.NewRouteAsync());

        bench.Engine.Session.AnswerToOtherChanges = null;

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());
    }

    [Fact]
    public async Task While_it_connects_there_is_no_route_to_change()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(50);
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });

        Assert.IsType<NewRouteResult.NotConnected>(await bench.Service.NewRouteAsync());
    }

    [Fact]
    public async Task One_program_gets_a_new_route_and_the_others_keep_theirs()
    {
        await using var bench = new ConnectionBench();
        var past = new AppMatcher(MatchKind.ExactPath, "/opt/game");
        bench.TunnelApps = [new AppRoute(Browser, TrafficPath.Tor, "token of the browser"), new AppRoute(past, TrafficPath.Direct, null)];
        await bench.ConnectedAsync(ConnectionBench.Request with { Coverage = new Coverage.SomeApps([]) });

        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync(Browser));
        Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync(Browser));
        Assert.IsType<NewRouteResult.NotPossible>(await bench.Service.NewRouteAsync(past));

        Assert.Equal(["take a new route for token of the browser", "take a new route for token of the browser"], bench.Calls.All.Where(call => call.StartsWith("take", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Another_exit_country_needs_no_reconnect()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var checks = bench.Calls.All.Count(call => call == "check traffic");

        Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, Dutch) }));

        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null } && bench.Calls.All.Count(call => call == "check traffic") > checks);
        Assert.Contains($"change exit to {Dutch}", bench.Calls.All);
        Assert.Single(bench.Engine.Starts);
        Assert.DoesNotContain("Reconnecting", bench.States);
    }

    [Fact]
    public async Task A_country_without_an_exit_changes_nothing_and_is_told()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.Session.AnswerToChangeOfExit = new Reason(ReasonCode.CountryHasNoExit);

        Assert.Equal(ReasonCode.CountryHasNoExit, (await bench.Service.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, Dutch) }))?.Code);

        // Also a new engine later has the exit that still counts.
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);
        Assert.Null(bench.Engine.Starts[1].Route.Exit);
    }

    /// <summary>The old engine is not trusted to have done it: programs would leave in the old country, and nobody would know.</summary>
    [Fact]
    public async Task The_notice_about_another_exit_goes_away_with_the_wish_for_the_first_one()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            if (bench.Engine.Starts[^1].Route.Exit is null) session.Report(100);
            else session.Exit(ReasonCode.PinnedExitUnavailable);
        };
        await bench.ConnectAsync(ConnectionBench.Request with { Route = new RouteChoice(null, new RelayPin.Relay(new string('A', 40)), ExitMayChange: true) });
        Assert.Equal(ConnectionNotices.OtherExit, (await bench.UntilAsync<ConnectionState.Connected>()).Notices);

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, Dutch) }));

        Assert.Equal(ConnectionNotices.None, bench.Service.Current.Notices);
        Assert.Equal(2, bench.Engine.Starts.Count);
    }

    [Fact]
    public async Task An_engine_that_cannot_change_its_exit_starts_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.Session.AnswerToChangeOfExit = new Reason(ReasonCode.EngineStopped);

        Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, Dutch) }));

        await bench.UntilConnectedAsync(2);
        Assert.Equal(Dutch, bench.Engine.Starts[1].Route.Exit);
    }

    /// <summary>In 3.x a click on Connect while connected only disconnected.</summary>
    [Fact]
    public async Task Other_bridges_start_the_engine_again_and_nothing_gets_out_meanwhile()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4));

        var shot = await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Way.Transport: Transport.Obfs4 });

        Assert.True(shot.SystemProxyOn);
        Assert.DoesNotContain("restore proxy", bench.Calls.All);
        Assert.DoesNotContain(bench.States, state => state is "Off" or "Disconnecting");
    }

    [Fact]
    public async Task What_goes_through_Tor_can_change_while_the_engine_goes_on()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Blocked));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes, SystemProxyOn: false });
        Assert.Equal(
            ["ask for rights", "start tunnel with block", "Tor is ready", "check tunnel", "restore proxy", "proxy is as before"],
            bench.Calls.All.SkipWhile(call => call != "ask for rights").Take(6));

        // The browser is never without the one or the other.
        var before = bench.Calls.All.Length;
        await bench.ConnectAsync(ConnectionBench.Request);
        var shot = await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.NotApplicable });
        Assert.Equal((true, false), (shot.SystemProxyOn, shot.TrafficBlocked));

        // The look at the traffic that the block has asked for can still come in between.
        Assert.Equal([$"set proxy to {shot.Ports!.Socks}", "stop tunnel"], bench.Calls.All[before..].Where(call => !call.StartsWith("check", StringComparison.Ordinal)).Take(2));

        await bench.ConnectAsync(ConnectionBench.OnlyPorts);
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: false });
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The address from the first connect can be hours old by then.</summary>
    [Fact]
    public async Task After_a_change_of_what_goes_through_Tor_the_exit_is_asked_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        Assert.Null(await bench.ApplyAsync(ConnectionBench.OnlyPorts));

        await bench.RunUntilAsync(_ => bench.Calls.All.Count(call => call == "check traffic") == 2, step: 0);
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The HTTP proxy opens anew then. Whoever is told the old port gets nowhere.</summary>
    [Fact]
    public async Task After_a_change_the_port_is_shown_that_is_open_now()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var port = FakeTorLab.FreePort();

        Assert.Null(await bench.ApplyAsync(ConnectionBench.Request with { Expert = ConnectionBench.Request.Expert with { HttpPort = port } }));

        await bench.UntilAsync(shot => shot.Ports?.Http == port);
        using var app = await Visitor.CallAsync(new IPEndPoint(IPAddress.Loopback, port));
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>Home says what goes through Tor. After a change that is what the user has just chosen, and not what he had before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_asked_for_last_is_shown_as_soon_as_it_is_taken(bool isConnected)
    {
        await using var bench = new ConnectionBench();
        if (!isConnected) bench.Engine.Script = session => session.Report(50);
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected or ConnectionState.Connecting { Now.Percent: 50 });
        bench.Helper.AnswerToPermission = new Reason(ReasonCode.AdminDeclined);
        if (isConnected)
        {
            Assert.NotNull(await bench.ApplyAsync(ConnectionBench.Whole));
            Assert.Equal(new Coverage.Browser(), bench.Service.Current.Coverage);
        }

        Assert.Null(await bench.ApplyAsync(ConnectionBench.OnlyPorts));

        Assert.Equal(new Coverage.PortOnly(), bench.Service.Current.Coverage);
    }

    [Fact]
    public async Task Rights_that_are_declined_leave_the_connection_as_it_is()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Helper.AnswerToPermission = new Reason(ReasonCode.AdminDeclined);

        Assert.Equal(ReasonCode.AdminDeclined, (await bench.Service.ApplyAsync(ConnectionBench.Blocked))?.Code);

        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: true });
        Assert.DoesNotContain("restore proxy", bench.Calls.All);
    }

    [Fact]
    public async Task A_wish_during_the_tries_counts_from_the_next_try_on()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(bench.Engine.Starts[^1].Route.Exit is null ? 50 : 100);
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });

        Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, Dutch) }));

        await bench.UntilAsync<ConnectionState.Connected>();
        Assert.Equal([null, Dutch], bench.Engine.Starts.Select(start => start.Route.Exit));
    }

    [Fact]
    public async Task While_off_a_wish_changes_nothing()
    {
        await using var bench = new ConnectionBench();
        Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Blocked));
        Assert.Empty(bench.Calls.All);
        Assert.Empty(bench.Shown);
    }

    /// <summary>Without a connection such a request would show the provider what it is about.</summary>
    [Fact]
    public async Task The_lists_of_bridges_are_renewed_only_while_a_connection_stands() // (3.9)
    {
        await using var bench = new ConnectionBench();
        bench.OnCheck = _ => Task.FromResult(bench.Renewals.IsEmpty && !bench.IsRenewing ? null : new Reason(ReasonCode.Internal, "It began too early"));
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Never, "RU"));
        Assert.True(bench.IsRenewing);
        bench.OnCheck = _ => Task.FromResult(bench.IsRenewing ? new Reason(ReasonCode.Internal, "It goes on without a connection") : null);
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);
        await bench.DisconnectAsync();

        Assert.False(bench.IsRenewing);
        Assert.Equal([(9050, "RU"), (9050, "RU")], bench.Renewals);
    }

    /// <summary>Otherwise a page that goes on after the click still shows the old exit.</summary>
    [Fact]
    public async Task Whoever_gets_an_answer_already_sees_what_has_changed()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null });
        var clicked = new ManualResetEventSlim();
        Task? answer = null;
        var cameBefore = false;
        bench.Service.Changed += shot =>
        {
            if (shot.State is not ConnectionState.Connected { Exit: null }) return;
            clicked.Wait();
            cameBefore = ((IAsyncResult)answer!).AsyncWaitHandle.WaitOne(TimeSpan.FromMilliseconds(100));
        };
        answer = bench.Service.NewRouteAsync();
        clicked.Set();
        await answer;

        Assert.False(cameBefore);
    }

    /// <summary>Whoever waits for an answer gets one, also if the connection ends just then.</summary>
    [Fact]
    public async Task Nobody_waits_for_ever_for_an_answer()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        await bench.ConnectedAsync();
        var gone = bench.DisconnectAsync();
        var route = bench.Service.NewRouteAsync();
        var change = bench.Service.ApplyAsync(ConnectionBench.OnlyPorts);
        gate.SetResult();
        await gone;

        Assert.IsType<NewRouteResult.NotConnected>(await route.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await change.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    /// <summary>The question to Tor is cancelled together with everything else, and nobody is left to answer.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_also_comes_if_the_connection_ends_while_Tor_is_asked(bool forRoute)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var asked = new TaskCompletionSource();
        bench.Engine.Session.OnQuestion = async cancel =>
        {
            asked.TrySetResult();
            await ConnectionBench.HangAsync(cancel);
        };
        Task answer = forRoute ? bench.Service.NewRouteAsync() : bench.Service.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, Dutch) });
        await asked.Task;
        await bench.DisconnectAsync();

        await answer.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

}
