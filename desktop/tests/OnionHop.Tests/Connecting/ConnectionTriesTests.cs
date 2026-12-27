using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Connecting;

/// <summary>Which ways into Tor get a try, when the next one comes, and what is learned from it.</summary>
public sealed class ConnectionTriesTests
{
    private static readonly ConnectionRequest AlwaysBridges = ConnectionBench.Bridges(BridgePolicy.Always);

    [Theory]
    [InlineData(BridgePolicy.Automatic, null, "Direct Obfs4 Snowflake WebTunnel")]
    [InlineData(BridgePolicy.Always, null, "Obfs4 Snowflake WebTunnel")]
    [InlineData(BridgePolicy.Never, null, "Direct")]
    [InlineData(BridgePolicy.FirstKind, Transport.Meek, "Meek Direct Obfs4 Snowflake WebTunnel")]
    [InlineData(BridgePolicy.OnlyKind, Transport.WebTunnel, "WebTunnel")]
    public async Task Each_choice_of_bridges_gives_its_ways_and_no_other(BridgePolicy policy, Transport? kind, string ways)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.TransportDidNotStart));

        Assert.Equal(ReasonCode.TransportDidNotStart, (await bench.FailedAsync(ConnectionBench.Bridges(policy, kind: kind))).Code);
        Assert.Equal(ways, string.Join(' ', bench.Service.Current.Attempts.Select(attempt => attempt.Way.Transport)));
        Assert.All(
            bench.Engine.Starts.Zip(bench.Service.Current.Attempts),
            pair => Assert.True(pair.First.Bridges.All(line => line.Transport == pair.Second.Way.Transport) && pair.First.Bridges.Length == pair.Second.BridgesOffered));
    }

    [Theory]
    [InlineData(ReasonCode.TransportDidNotStart)]
    [InlineData(ReasonCode.NoTraffic)]
    public async Task Own_bridges_are_used_alone_and_all_of_them_get_a_try(ReasonCode reason) // (#70)
    {
        await using var bench = new ConnectionBench { OnCheck = _ => Task.FromResult<Reason?>(new Reason(reason)) };
        if (reason != ReasonCode.NoTraffic) bench.Engine.OnStart = _ => throw new ReasonException(new Reason(reason));
        var own = Bridges(Sample.Obfs4, 30);
        var request = ConnectionBench.Bridges(BridgePolicy.Own);
        await bench.FailedAsync(request with { Bridges = request.Bridges with { Own = own } });

        Assert.Equal(own.ToHashSet(), bench.Engine.Starts.SelectMany(start => start.Bridges).ToHashSet());
    }

    /// <summary>A direct start can hang for no reason at 50 percent, and the next one goes well.</summary>
    [Fact]
    public async Task A_direct_start_that_hangs_after_the_first_relay_gets_a_second_try()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(bench.Engine.Starts.Count == 1 ? 50 : 100);
        await bench.ConnectAsync();

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected, step: 5);

        Assert.Equal([(ReasonCode?)ReasonCode.DownloadStalled, null], shot.Attempts.Select(attempt => attempt.Reason?.Code));
        Assert.All(shot.Attempts, attempt => Assert.Equal(Transport.Direct, attempt.Way.Transport));
    }

    [Fact]
    public async Task There_is_no_third_direct_try_and_no_second_one_if_nobody_answered()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(50);
        await bench.ConnectAsync();
        Assert.Equal(2, (await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10)).Attempts.Length);

        bench.Engine.Script = session => session.Report(5);
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting);
        Assert.Single((await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10)).Attempts);
    }

    /// <summary>The last try is often a way that nobody expected to work.</summary>
    [Fact]
    public async Task The_reason_is_that_of_the_try_that_came_furthest()
    {
        await using var bench = new ConnectionBench();
        int[] reached = [5, 60, 5];
        bench.Engine.Script = session => session.Report(reached[bench.Engine.Starts.Count - 1]);
        await bench.ConnectAsync(AlwaysBridges);

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10);

        Assert.Equal(ReasonCode.DownloadStalled, (await bench.FailureAsync()).Code);
        Assert.Equal(reached, shot.Attempts.Select(attempt => attempt.Percent));
        Assert.Equal(ReasonCode.NoConnectionToBridge, shot.Attempts[^1].Reason?.Code);
    }

    [Fact]
    public async Task A_reason_that_would_hit_every_way_ends_the_tries()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.PortBusy));

        Assert.Equal(ReasonCode.PortBusy, (await bench.FailedAsync(AlwaysBridges)).Code);
        Assert.Single(bench.Engine.Starts);
    }

    [Fact]
    public async Task Bridges_that_fail_are_no_failure_while_Tor_moves_on() // (#44)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            for (var percent = 5; percent < 100; percent += 5) session.Report(percent, ReasonCode.NoConnectionToBridge);
            session.Report(100);
        };

        Assert.Equal(AttemptResult.Works, Assert.Single((await bench.ConnectedAsync(AlwaysBridges)).Attempts).Result);
    }

    [Theory]
    [InlineData(true, ReasonCode.TransportBlockedLocally)]
    [InlineData(false, ReasonCode.NoConnectionToBridge)]
    public async Task Bridges_that_answer_OnionHop_but_not_the_bridge_program_mean_a_firewall_here(bool answersUs, ReasonCode reason) // (#74)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(5);
        bench.OnTest = (order, _) => Task.FromResult(answersUs ? BridgeTestResult.None with { Answered = order.Plan.Attempts[0].Bridges } : BridgeTestResult.None);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4));

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        Assert.Equal(reason, (await bench.FailureAsync()).Code);
    }

    /// <summary>With some public bridges Tor says 100 percent, and then no page opens.</summary>
    [Fact]
    public async Task Without_real_data_other_bridges_of_the_kind_get_a_try_but_at_most_three() // (#98)
    {
        var all = Bridges(Sample.Obfs4, 90);
        await using var bench = new ConnectionBench { Known = all, Advice = PlanningSamples.Map("de", ["obfs4"], [.. all.Take(4).Select(line => line.Raw)]) };
        bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic));

        Assert.Equal(ReasonCode.NoTraffic, (await bench.FailedAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4))).Code);
        Assert.Equal(3, bench.Engine.Starts.Count);
        var used = bench.Engine.Starts.SelectMany(start => start.Bridges).ToList();
        Assert.Equal(used.Count, used.Distinct().Count());
        Assert.DoesNotContain("Connected", bench.States);
    }

    /// <summary>Whoever has chosen fronts of his own, or the AMP cache, may be cut off or seen without them. All tries have them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Other_bridges_of_the_kind_are_reached_in_the_way_that_the_user_has_chosen(bool viaAmpCache) // (#45, #93)
    {
        await using var bench = new ConnectionBench { Known = Bridges(Sample.Snowflake, 30) };
        bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic));
        var request = ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Snowflake);
        await bench.FailedAsync(request with { Bridges = request.Bridges with { ViaAmpCache = viaAmpCache, Fronts = ["own.example"] } });

        var used = bench.Engine.Starts.Select(start => start.Bridges).ToList();
        Assert.Equal([12, 12, 6], used.Select(bridges => bridges.Length));
        Assert.Equal(30, used.SelectMany(bridges => bridges).Select(line => line.Fingerprint).Distinct().Count());
        Assert.All(used.SelectMany(bridges => bridges), line => Assert.True(viaAmpCache ? line.UsesAmpCache() : line.Args.Value("fronts") == "own.example"));
        Assert.All(bench.Service.Current.Attempts, attempt => Assert.Equal(viaAmpCache, attempt.Way.ViaAmpCache));
    }

    [Fact]
    public async Task Other_bridges_of_the_kind_also_keep_to_the_ports_that_are_allowed()
    {
        var open = Bridges(Sample.Obfs4, 20);
        await using var bench = new ConnectionBench { Known = [.. open, .. open.Select(line => Sample.Line(line.Raw.Replace(":443", ":8443", StringComparison.Ordinal).Replace("192.0.2.", "198.51.100.", StringComparison.Ordinal)))] };
        bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic));
        var request = ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4);
        await bench.FailedAsync(request with { Expert = request.Expert with { Tor = request.Expert.Tor with { AllowedPorts = [443] } } });

        Assert.Equal([12, 8], bench.Engine.Starts.Select(start => start.Bridges.Length));
        Assert.All(bench.Engine.Starts.SelectMany(start => start.Bridges), line => Assert.Equal(443, line.Port));
    }

    /// <summary>What did not carry an hour ago may do so now, and otherwise nothing would be left at some time.</summary>
    [Fact]
    public async Task Every_round_has_all_bridges_again()
    {
        await using var bench = new ConnectionBench { Known = Bridges(Sample.Obfs4, 24) };
        bench.OnCheck = _ => Task.FromResult(bench.Engine.Starts.Count % 2 == 1 ? new Reason(ReasonCode.NoTraffic) : null);
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4));
        Assert.Equal(2, bench.Engine.Starts.Count);

        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);

        Assert.Equal(4, bench.Engine.Starts.Count);
        Assert.Equal(2, bench.Service.Current.Attempts.Length);
    }

    [Fact]
    public async Task Only_a_way_with_real_data_is_remembered_and_leads_the_next_time() // (#98)
    {
        await using var bench = new ConnectionBench();
        bench.OnCheck = _ => Task.FromResult(bench.Engine.Starts[^1].Bridges[0].Transport == Transport.WebTunnel ? null : new Reason(ReasonCode.NoTraffic));
        await bench.ConnectedAsync(AlwaysBridges);
        await bench.DisconnectAsync();
        var past = bench.Memory.Load().In("DE/home", bench.Time.GetUtcNow());
        Assert.Equal(Transport.WebTunnel, past.Worked);
        Assert.Equal([Transport.Obfs4, Transport.Snowflake], past.Failed.Order());

        await bench.ConnectedAsync(AlwaysBridges);

        var attempt = Assert.Single(bench.Service.Current.Attempts);
        Assert.Equal((Transport.WebTunnel, AttemptOrigin.WorkedHereBefore), (attempt.Way.Transport, attempt.Origin));
    }

    /// <summary>Behind a Wi-Fi without internet all ways fail. What always worked there must not be forgotten for that.</summary>
    [Fact]
    public async Task Failures_count_only_if_somebody_has_answered()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.DisconnectAsync();
        bench.Engine.Script = session => session.Report(5);
        bench.OnInternet = _ => Task.FromResult(false);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Automatic));

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10);

        Assert.Equal(new { Worked = (Transport?)Transport.Direct, Failed = 0 }, PastOf(bench, "??/home"));
        Assert.Equal(new { Worked = (Transport?)null, Failed = 0 }, PastOf(bench, "DE/home"));
    }

    /// <summary>A round that had no internet says nothing about the kinds, also when the next one has some.</summary>
    [Fact]
    public async Task Failures_without_internet_are_not_counted_later_either()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(AlwaysBridges);
        bench.Engine.Script = session => session.Report(5);
        bench.OnInternet = _ => Task.FromResult(false);
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.NoInternet, step: 10);
        Assert.Equal(3, bench.Service.Current.Attempts.Length);

        bench.Engine.Script = session => session.Report(100);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);

        Assert.Equal(new { Worked = (Transport?)Transport.Obfs4, Failed = 0 }, PastOf(bench, "DE/home"));
    }

    [Fact]
    public async Task Failures_count_as_soon_as_one_bridge_has_answered_the_test()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(5);
        bench.OnTest = (_, _) => Task.FromResult(BridgeTestResult.None with { Answered = [PlanningSamples.Known.First(line => line.Transport == Transport.Snowflake)] });
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.Always, "RU"));

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        Assert.Equal(new { Worked = (Transport?)null, Failed = 3 }, PastOf(bench, "RU/home"));
    }

    [Theory]
    [InlineData(true, ReasonCode.NothingGetsOut)]
    [InlineData(false, ReasonCode.NoNetwork)]
    public async Task If_nobody_at_all_answers_it_is_the_network_and_not_Tor(bool hasNetwork, ReasonCode reason) // (#43)
    {
        await using var bench = new ConnectionBench { OnInternet = _ => Task.FromResult(false) };
        bench.Engine.Script = session => session.Report(5);
        if (!hasNetwork) bench.Cards = [];
        await bench.ConnectAsync();

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        Assert.Equal(reason, (await bench.FailureAsync()).Code);
    }

    /// <summary>Some countries block just the addresses that are asked, and the first relay has proven that there is a way out.</summary>
    [Fact]
    public async Task Whoever_reached_a_relay_is_never_told_to_have_no_internet() // (#43)
    {
        await using var bench = new ConnectionBench { OnInternet = _ => throw new InvalidOperationException("Not asked.") };
        bench.Engine.Script = session => session.Report(50);
        await bench.ConnectAsync();

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10);

        Assert.Equal(ReasonCode.DownloadStalled, (await bench.FailureAsync()).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_chosen_exit_that_is_gone_is_told_and_only_replaced_if_that_is_allowed(bool mayChange) // (3.12.1, 3.13)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            if (bench.Engine.Starts[^1].Route.Exit is null) session.Report(100);
            else session.Exit(ReasonCode.PinnedExitUnavailable);
        };
        var route = new RouteChoice(null, new RelayPin.Relay(new string('A', 40)), mayChange);
        await bench.ConnectAsync(ConnectionBench.Request with { Route = route });

        if (mayChange)
        {
            Assert.Equal(ConnectionNotices.OtherExit, (await bench.UntilAsync<ConnectionState.Connected>()).Notices);
            Assert.Equal([route, route with { Exit = null }], bench.Engine.Starts.Select(start => start.Route));

            // The next engine asks for the chosen one again, and it is back.
            bench.Engine.Script = session => session.Report(100);
            bench.Engine.Session.Exit(ReasonCode.EngineStopped);
            Assert.Equal(ConnectionNotices.None, (await bench.UntilConnectedAsync(2)).Notices);
            Assert.Equal(route, bench.Engine.Starts[^1].Route);
        }
        else
        {
            Assert.Equal(ReasonCode.PinnedExitUnavailable, (await bench.FailureAsync()).Code);
            Assert.Single(bench.Engine.Starts);
        }
    }

    [Fact]
    public async Task A_country_that_the_user_names_is_remembered_and_a_guess_is_not()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.DisconnectAsync();
        Assert.Null(bench.Memory.Load().CountryAt(bench.Time.GetUtcNow()));

        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Automatic, "IR"));

        Assert.Equal("IR", bench.Memory.Load().CountryAt(bench.Time.GetUtcNow()));
    }

    /// <summary>What fails after a change says nothing about the new network, and what was found out about the old one does not count.</summary>
    [Fact]
    public async Task A_change_of_the_network_begins_the_tries_again()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(bench.Engine.Starts.Count == 1 ? 50 : 100);
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });
        var (starts, goesOn) = (new TaskCompletionSource(), new TaskCompletionSource());
        bench.Engine.OnStart = async cancel =>
        {
            starts.TrySetResult();
            await goesOn.Task.WaitAsync(cancel);
        };
        bench.Network.MoveTo(new NetworkKey("other"));
        await starts.Task.InTimeAsync();

        // The other network says something again, and the tries have already begun anew for it.
        bench.Network.MoveTo(bench.Network.Current);
        Assert.IsType<NewRouteResult.NotConnected>(await bench.Service.NewRouteAsync());
        goesOn.SetResult();

        var shot = await bench.UntilAsync<ConnectionState.Connected>();

        Assert.Single(shot.Attempts);
        Assert.Equal(["start Tor", "stop Tor", "Tor is gone", "start Tor", "check traffic"], bench.Calls.All[..5]);
        Assert.Equal(new { Worked = (Transport?)Transport.Direct, Failed = 0 }, PastOf(bench, "??/other"));
        Assert.Equal(new { Worked = (Transport?)null, Failed = 0 }, PastOf(bench, "??/home"));
    }

    /// <summary>The test of the bridges and the question for rights are no work for a computer where an old engine still tries.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tries_that_begin_again_first_end_the_old_engine(bool byNetwork)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(bench.Engine.Starts.Count == 1 ? 50 : 100);
        var request = ConnectionBench.Bridges(BridgePolicy.Always, "RU");
        await bench.ConnectAsync(request);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });
        var before = bench.Calls.All.Length;
        if (byNetwork) bench.Network.MoveTo(new NetworkKey("other"));
        else Assert.Null(await bench.Service.ApplyAsync(request with { Coverage = new Coverage.WholeComputer([]) }));

        await bench.UntilAsync<ConnectionState.Connected>();

        string[] again = byNetwork ? ["test bridges", "start Tor"] : ["ask for rights", "test bridges", "start Tor"];
        Assert.Equal(["stop Tor", "Tor is gone", .. again], bench.Calls.All[before..].Take(2 + again.Length));
    }

    /// <summary>The window of the system would close and open again under the mouse.</summary>
    [Fact]
    public async Task A_change_of_the_network_does_not_ask_twice_for_rights()
    {
        await using var bench = new ConnectionBench();
        var (asked, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        bench.Helper.OnCall = async (call, cancel) =>
        {
            if (call != "ask for rights") return;
            asked.TrySetResult();
            await answer.Task.WaitAsync(cancel);
        };
        await bench.ConnectAsync(ConnectionBench.Whole);
        await asked.Task.InTimeAsync();
        bench.Network.MoveTo(new NetworkKey("other"));
        await Task.Delay(20, TestContext.Current.CancellationToken); // Time for a second question that would be wrong.
        answer.SetResult();
        await bench.UntilAsync<ConnectionState.Connected>();

        Assert.Single(bench.Calls.All, call => call == "ask for rights");
        Assert.Equal(Transport.Direct, bench.Memory.Load().In("??/other", bench.Time.GetUtcNow()).Worked);
    }

    [Fact]
    public async Task News_about_the_same_network_do_not_disturb_the_tries()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(50);
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });
        bench.Network.MoveTo(bench.Network.Current);
        bench.Engine.Session.Report(100);
        await bench.UntilAsync<ConnectionState.Connected>();

        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The network has no name, for example behind a router that nobody can see. Nothing is remembered then, and nothing breaks.</summary>
    [Fact]
    public async Task A_network_without_a_name_is_no_problem()
    {
        await using var bench = new ConnectionBench();
        bench.Network.MoveTo(null);
        await bench.ConnectedAsync();

        Assert.Equal(NetworkMemory.Empty.ToJson(), bench.Memory.Load().ToJson());
    }

    /// <summary>Of one kind, each with a fingerprint of its own like real ones.</summary>
    private static ImmutableArray<BridgeLine> Bridges(Func<int, string> line, int count) =>
        [.. Enumerable.Range(1, count).Select(number => Sample.Line(line(number).Replace(Sample.Fingerprint, $"{number:D40}", StringComparison.Ordinal)))];

    private static object PastOf(ConnectionBench bench, string network)
    {
        var past = bench.Memory.Load().In(network, bench.Time.GetUtcNow());
        return new { past.Worked, Failed = past.Failed.Count };
    }
}
