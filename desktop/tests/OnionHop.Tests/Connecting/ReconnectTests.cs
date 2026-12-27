using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Connecting;

/// <summary>What happens when a connection that stands is lost.</summary>
public sealed class ReconnectTests
{
    private static readonly Reason NoPage = new(ReasonCode.NoTraffic);

    /// <summary>The proxy stays set and the ports stay open, so no program finds a way past Tor or has to be told a new port.</summary>
    [Fact]
    public async Task An_engine_that_ends_is_started_again_and_proxy_and_ports_stay() // (#81)
    {
        await using var bench = new ConnectionBench();
        var request = ConnectionBench.Request with { Expert = ConnectionBench.Request.Expert with { SocksPort = FakeTorLab.FreePort() } };
        bench.Engine.Script = session =>
        {
            session.Route = new RouteInfo(RouteKnowledge.Known, null, false, null, new RelayHop("exit", "NL"));
            session.Report(100);
        };
        await bench.ConnectAsync(request);
        var ports = (await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected { Exit: not null }, Ports: not null })).Ports!;
        bench.Time.Advance(TimeSpan.FromSeconds(1));
        await bench.UntilAsync(shot => shot.Traffic is not null);
        var before = bench.Calls.All.Length;
        var gate = new TaskCompletionSource();
        bench.Engine.OnStart = _ => gate.Task;
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        var between = await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { Now: not null });
        Assert.Equal((ports, true), (between.Ports!, between.SystemProxyOn));
        Assert.Equal((RouteInfo.Unknown, null), (between.Route, between.Traffic)); // They belong to the engine that is gone.
        Assert.Equal(ReasonCode.EngineStopped, ((ConnectionState.Reconnecting)between.State).Cause.Code);
        Assert.StartsWith("HTTP/1.1 503", await AskProxyAsync(ports), StringComparison.Ordinal);
        gate.SetResult();

        Assert.Equal(ports, (await bench.UntilAsync<ConnectionState.Connected>()).Ports);
        Assert.Equal(["stop Tor", "Tor is gone", "start Tor", "check traffic"], bench.Calls.All[before..]);
        Assert.Equal(["Connected", "Reconnecting", "Connected"], bench.States[^3..]);
    }

    [Fact]
    public async Task The_kind_that_worked_goes_first_in_a_reconnect()
    {
        await using var bench = new ConnectionBench();
        bench.Network.MoveTo(null); // So that the memory of the network cannot help.
        bench.OnCheck = _ => Task.FromResult(bench.Engine.Starts[^1].Bridges is [{ Transport: Transport.Snowflake }, ..] ? null : NoPage);
        await bench.ConnectedAsync(ConnectionBench.Bridges(BridgePolicy.Always));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilAsync<ConnectionState.Reconnecting>();

        Assert.Equal(Transport.Snowflake, Assert.Single((await bench.UntilAsync<ConnectionState.Connected>()).Attempts).Way.Transport);
    }

    [Fact]
    public async Task The_pauses_grow_and_the_last_one_stays()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineStopped));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        Assert.Equal([15, 30, 60, 120, 300, 300], await PausesAsync(bench, 6));
    }

    [Theory]
    [InlineData(59, 15)]
    [InlineData(60, 0)]
    public async Task After_a_minute_that_went_well_the_pauses_begin_from_the_start(int seconds, int pause)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilAsync<ConnectionState.Reconnecting>();
        await bench.UntilAsync<ConnectionState.Connected>();
        bench.Time.Advance(TimeSpan.FromSeconds(seconds));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        if (pause > 0) Assert.Equal([pause], await PausesAsync(bench, 1));
        await bench.UntilConnectedAsync(3);
        Assert.Equal(pause > 0, bench.Shown.Any(shot => shot.State is ConnectionState.Reconnecting { NextTry: not null }));
    }

    [Fact]
    public async Task What_only_the_user_can_change_ends_a_reconnect()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.PortBusy));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        Assert.Equal(ReasonCode.PortBusy, (await bench.FailureAsync()).Code);
        Assert.Equal(["restore proxy", "proxy is as before"], bench.Calls.All[^2..]);
        Assert.False(bench.Service.Current.SystemProxyOn);
    }

    [Fact]
    public async Task A_cancel_in_the_pause_undoes_everything_at_once()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineStopped));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { NextTry: not null });

        await bench.DisconnectAsync();

        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
        Assert.Equal(["restore proxy", "proxy is as before"], bench.Calls.All[^2..]);
    }

    /// <summary>It is no longer the connection that was lost, so its reason says nothing about this one.</summary>
    [Fact]
    public async Task A_change_during_a_reconnect_begins_a_new_connection()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineStopped));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { NextTry: not null });
        bench.Engine.OnStart = _ => Task.CompletedTask;
        var before = bench.States.Length;

        Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Request with { Engine = TorEngineKind.ArtiHop }));
        await bench.UntilAsync<ConnectionState.Connected>();

        Assert.DoesNotContain("Reconnecting", bench.States[before..]);
        Assert.Contains("Connecting", bench.States[before..]);
    }

    /// <summary>Another Wi-Fi is just what makes the next try worth it.</summary>
    [Fact]
    public async Task A_change_of_the_network_ends_the_pause()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineStopped));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        Assert.Equal([15, 30, 60], await PausesAsync(bench, 3));
        await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { NextTry: { } next } && next == bench.Time.GetUtcNow().AddMinutes(2));

        // If it does not work there either, the pauses begin from the start.
        bench.Network.MoveTo(new NetworkKey("other"));
        await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { NextTry: { } next } && next == bench.Time.GetUtcNow().AddSeconds(15));

        bench.Engine.OnStart = _ => Task.CompletedTask;
        bench.Network.MoveTo(new NetworkKey("home"));
        await bench.UntilAsync<ConnectionState.Connected>();
    }

    /// <summary>A whole evening without internet began once, and the reason is not Tor, also when new engines are tried meanwhile.</summary>
    [Fact]
    public async Task No_internet_is_said_since_it_began_and_as_the_cause()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(NoPage), _ => Task.FromResult(false));
        bench.Engine.Script = session => session.Report(5);
        bench.Network.MoveTo(null);
        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 4, step: 5);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.NoInternet, step: 5);

        Assert.Single(bench.Shown.Select(shot => shot.State).OfType<ConnectionState.NoInternet>().Select(state => state.Since).Distinct());
        Assert.All(bench.Shown.Select(shot => shot.State).OfType<ConnectionState.Reconnecting>(), state => Assert.Equal(ReasonCode.NothingGetsOut, state.Cause.Code));

        // Then somebody answers, and Tor still does not work. That is something else.
        bench.OnInternet = _ => Task.FromResult(true);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Reconnecting { Cause.Code: not ReasonCode.NothingGetsOut, NextTry: not null }, step: 5);
        bench.OnInternet = _ => Task.FromResult(false);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.NoInternet, step: 5);
        Assert.Equal(2, bench.Shown.Select(shot => shot.State).OfType<ConnectionState.NoInternet>().Select(state => state.Since).Distinct().Count());
    }

    /// <summary>Where only a proxy leads out, a direct question gets no answer although all is well.</summary>
    [Fact]
    public async Task Whether_there_is_internet_is_always_asked_through_the_proxy_of_the_user()
    {
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "proxy.example", 1080, null, null);
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Request with { UpstreamProxy = proxy });
        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(NoPage), _ => Task.FromResult(false));
        bench.Engine.Script = session => session.Report(5);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.NoInternet, step: 5);
        Assert.NotEmpty(bench.WaysToInternet);
        Assert.All(bench.WaysToInternet, way => Assert.Equal(proxy, way));
        bench.WaysToInternet.Clear();

        // Until now the engine that stands was looked at. Then new ones are tried, and none of them gets anywhere.
        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 3, step: 5);
        Assert.NotEmpty(bench.WaysToInternet);
        Assert.All(bench.WaysToInternet, way => Assert.Equal(proxy, way));
    }

    /// <summary>The engine that has its circuits is worth more than a new one, so it stays as long as nobody at all answers.</summary>
    [Fact]
    public async Task Without_internet_the_engine_waits_and_goes_on()
    {
        await using var bench = new ConnectionBench();
        var since = Connected(await bench.ConnectedAsync()).Since;
        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(NoPage), _ => Task.FromResult(false));
        bench.Network.MoveTo(null);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.NoInternet);
        Assert.True(bench.Service.Current.SystemProxyOn);

        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(null), _ => Task.FromResult(true));
        bench.Network.MoveTo(new NetworkKey("home"));

        Assert.Equal(since, Connected(await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected)).Since);
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>Tor takes a new route or another exit also without internet. That it does so is no page.</summary>
    [Theory]
    [InlineData("new route")]
    [InlineData("other exit")]
    [InlineData("rights declined")]
    [InlineData("other network")]
    public async Task Without_internet_nothing_says_connected_until_a_page_comes(string what)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(NoPage), _ => Task.FromResult(false));
        bench.Network.MoveTo(null);
        var offline = (await bench.RunUntilAsync(shot => shot.State is ConnectionState.NoInternet)).State;
        var before = bench.Shown.Length;

        bench.Helper.AnswerToPermission = new Reason(ReasonCode.AdminDeclined);
        if (what == "new route") Assert.IsType<NewRouteResult.Taken>(await bench.Service.NewRouteAsync());
        else if (what == "other exit") Assert.Null(await bench.Service.ApplyAsync(ConnectionBench.Request with { Route = new RouteChoice(null, new RelayPin.Country("nl")) }));
        else if (what == "rights declined") Assert.NotNull(await bench.Service.ApplyAsync(ConnectionBench.Whole));
        else bench.Network.MoveTo(new NetworkKey("other"));
        await bench.RunForAsync(10);

        Assert.All(bench.Shown[before..], shot => Assert.True(shot.State == offline || shot.State is ConnectionState.NeedsPermission, $"{shot.State}"));
        Assert.Equal(offline, bench.Service.Current.State);
        bench.OnCheck = _ => Task.FromResult<Reason?>(null);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);
    }

    /// <summary>Some countries block just the addresses that are asked, so after a while a new engine is tried all the same.</summary>
    [Fact]
    public async Task If_nobody_answers_for_long_a_new_engine_is_tried_again_and_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(NoPage), _ => Task.FromResult(false));
        bench.Network.MoveTo(null);
        bench.Engine.Script = session => session.Exit(ReasonCode.NothingAnswered);
        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 7, most: 600);
        Assert.IsNotType<ConnectionState.Failed>(bench.Service.Current.State);
        Assert.Contains("NoInternet", bench.States);

        // Most computers do not say when the internet is back, so the pauses never get longer than a minute.
        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 8, most: 65);
        bench.Engine.Script = session => session.Report(100);

        bench.OnCheck = _ => Task.FromResult<Reason?>(null);
        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected, most: 600);
    }

    /// <summary>The other network may need its time too, for example until somebody has signed in to the Wi-Fi.</summary>
    [Fact]
    public async Task Another_network_without_internet_gets_the_whole_time_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        (bench.OnCheck, bench.OnInternet) = (_ => Task.FromResult<Reason?>(NoPage), _ => Task.FromResult(false));
        bench.Network.MoveTo(null);
        await bench.RunForAsync(60);
        bench.Network.MoveTo(new NetworkKey("other"));

        await bench.RunForAsync(100);
        Assert.Single(bench.Engine.Starts);
        Assert.IsType<ConnectionState.NoInternet>(bench.Service.Current.State);

        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 2, most: 60);
    }

    /// <summary>What it sees is only how the old network goes away.</summary>
    [Fact]
    public async Task A_look_that_runs_while_the_network_changes_does_not_count()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var (asks, isGone) = (new TaskCompletionSource(), new TaskCompletionSource());
        bench.OnCheck = async cancel =>
        {
            asks.TrySetResult();
            await isGone.Task.WaitAsync(cancel);
            return NoPage;
        };
        await bench.RunUntilAsync(_ => asks.Task.IsCompleted, step: 10);

        bench.Network.MoveTo(new NetworkKey("other"));
        Assert.IsNotType<NewRouteResult.NotConnected>(await bench.Service.NewRouteAsync(new AppMatcher(MatchKind.ExactPath, "/opt/browser")));
        bench.OnCheck = _ => Task.FromResult<Reason?>(null);
        isGone.SetResult();
        await bench.RunForAsync(10);

        Assert.DoesNotContain("Reconnecting", bench.States);
        Assert.Single(bench.Engine.Starts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_change_of_the_network_it_is_looked_at_once_whether_the_engine_still_carries(bool stillCarries)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        if (!stillCarries) bench.OnCheck = _ => Task.FromResult(bench.Engine.Starts.Count == 1 ? NoPage : null);
        var checks = Checks(bench);

        // It comes as several pieces of news in a row.
        bench.Network.MoveTo(null);
        bench.Network.MoveTo(new NetworkKey("other"));
        await bench.RunUntilAsync(_ => Checks(bench) > checks);
        await bench.UntilConnectedAsync(stillCarries ? 1 : 2);
        await bench.RunForAsync(5);

        Assert.Equal(stillCarries ? 1 : 2, bench.Engine.Starts.Count);
        Assert.Equal(checks + (stillCarries ? 1 : 2), Checks(bench));
    }

    /// <summary>A Tor that has died without a word says nothing. Only a page tells.</summary>
    [Fact]
    public async Task Now_and_then_it_is_looked_whether_the_connection_still_carries()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.RunForAsync(290);
        Assert.Equal(1, Checks(bench));
        bench.OnCheck = _ => Task.FromResult(bench.Engine.Starts.Count == 1 ? NoPage : null);

        await bench.RunUntilAsync(_ => bench.Engine.Starts.Count == 2);

        await bench.UntilConnectedAsync(2);
        Assert.Contains(bench.Shown, shot => shot.State is ConnectionState.Reconnecting { Cause.Code: ReasonCode.NoTraffic });
    }

    [Fact]
    public async Task A_look_that_breaks_is_a_lost_connection_and_never_the_end_of_everything()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.OnCheck = _ => bench.Engine.Starts.Count == 1 ? throw new IOException("gone") : Task.FromResult<Reason?>(null);
        bench.Network.MoveTo(new NetworkKey("other"));

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected && bench.Engine.Starts.Count == 2);
    }

    [Fact]
    public async Task A_chosen_exit_that_goes_away_later_is_told_too() // (3.13)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Request with { Route = new RouteChoice(null, new RelayPin.Relay(new string('B', 40))) });
        bench.Engine.Script = session => session.Exit(ReasonCode.PinnedExitUnavailable);
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);

        Assert.Equal(ReasonCode.PinnedExitUnavailable, (await bench.FailureAsync()).Code);
    }

    private static int Checks(ConnectionBench bench) => bench.Calls.All.Count(call => call == "check traffic");

    private static ConnectionState.Connected Connected(Snapshot shot) => (ConnectionState.Connected)shot.State;

    /// <summary>Waits each pause out, and says how long they were.</summary>
    private static async Task<List<double>> PausesAsync(ConnectionBench bench, int count)
    {
        var pauses = new List<double>();
        DateTimeOffset? last = null;
        while (pauses.Count < count)
        {
            var shot = await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { NextTry: { } next } && next != last);
            last = ((ConnectionState.Reconnecting)shot.State).NextTry;
            pauses.Add((last!.Value - bench.Time.GetUtcNow()).TotalSeconds);
            bench.Time.Advance(TimeSpan.FromSeconds(pauses[^1]));
        }

        return pauses;
    }

    private static async Task<string> AskProxyAsync(LocalPorts ports)
    {
        using var app = await Visitor.CallAsync(new IPEndPoint(IPAddress.Loopback, ports.Http!.Value));
        await app.SendAsync("GET http://example.org/ HTTP/1.0\r\n\r\n");
        return await app.ReadToEndAsync();
    }
}
