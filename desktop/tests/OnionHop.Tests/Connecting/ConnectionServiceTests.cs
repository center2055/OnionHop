using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;

namespace OnionHop.Tests.Connecting;

public sealed class ConnectionServiceTests
{
    private static readonly string[] AllUndone = ["restore proxy", "proxy is as before", "stop Tor", "Tor is gone"];

    [Fact]
    public async Task Goes_from_off_to_connected_and_back()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Report(30);
            session.Report(100);
        };

        var connected = await bench.ConnectedAsync();
        await bench.DisconnectAsync();

        // A port that nobody listens on yet is not shown.
        Assert.All(bench.Shown.Where(shot => shot.State is ConnectionState.Connecting { Now.Percent: < 100 }), shot => Assert.Null(shot.Ports));
        Assert.Equal(["Preparing", "Connecting", "Checking", "Connected", "Disconnecting", "Off"], bench.States);
        Assert.Equal(["start Tor", "check traffic", "set proxy to 9050", .. AllUndone], bench.Calls.All);
        Assert.Equal((true, 9050, new Coverage.Browser()), (connected.SystemProxyOn, connected.Ports?.Socks, connected.Coverage));
        Assert.Equal(new ConnectionState.Connected(bench.Time.GetUtcNow(), Way.Direct, null), connected.State);
        Assert.Equal(AttemptResult.Works, Assert.Single(connected.Attempts).Result);
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
    }

    [Fact]
    public async Task Shows_how_far_the_engine_is_and_never_goes_back()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Report(50);
            session.Report(10);
        };
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 50 });
        bench.Time.Advance(TimeSpan.FromSeconds(5));
        bench.Engine.Session.Report(75);

        var shot = await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 75 });

        var attempt = Assert.Single(shot.Attempts);
        Assert.Equal((BootstrapStage.Circuits, TimeSpan.FromSeconds(5), AttemptResult.Running), (attempt.Reached, attempt.Elapsed, attempt.Result));
        Assert.Same(attempt, ((ConnectionState.Connecting)shot.State).Now);
        Assert.DoesNotContain(bench.Shown, shown => shown.State is ConnectionState.Connecting { Now.Percent: 10 });
    }

    [Fact]
    public async Task Snapshots_come_in_order_and_each_only_once()
    {
        await using var bench = new ConnectionBench();
        for (var round = 0; round < 20; round++)
        {
            await bench.ConnectedAsync();
            await bench.DisconnectAsync();
        }

        var last = bench.Service.Current;
        await bench.DisconnectAsync(); // Changes nothing, so it is no news.

        Assert.Same(last, bench.Service.Current);
        Assert.Equal(Enumerable.Range(1, bench.Shown.Length).Select(number => (long)number), bench.Shown.Select(shot => shot.Version));
    }

    [Fact]
    public async Task The_engine_starts_with_what_was_asked_for()
    {
        await using var bench = new ConnectionBench();
        var route = new RouteChoice(new RelayPin.Country("aa"), new RelayPin.Country("bb"));
        var proxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, null, null);
        var options = new TorOptions(Ipv6: true, Padding: false, CircuitMinutes: 20, [443]);
        await bench.ConnectAsync(ConnectionBench.Request with
        {
            Route = route,
            UpstreamProxy = proxy,
            Expert = ConnectionBench.Request.Expert with { SocksPort = 9999, Tor = options },
        });
        await bench.UntilAsync<ConnectionState.Connected>();

        Assert.Equal(new EngineStart(9999, [], route, proxy, Share: null, options), Assert.Single(bench.Engine.Starts));
        Assert.Contains("set proxy to 9999", bench.Calls.All);
    }

    [Fact]
    public async Task Only_ports_never_touches_the_system_proxy()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectAsync(ConnectionBench.Request with { Coverage = new Coverage.PortOnly() });

        Assert.False((await bench.UntilAsync<ConnectionState.Connected>()).SystemProxyOn);
        await bench.DisconnectAsync();
        Assert.Equal(["start Tor", "check traffic", "stop Tor", "Tor is gone"], bench.Calls.All);
    }

    [Fact]
    public async Task Socks_only_reaches_the_system_proxy()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectAsync(ConnectionBench.Request with { Coverage = new Coverage.Browser(SocksOnly: true) });
        await bench.UntilAsync<ConnectionState.Connected>();

        Assert.Contains("set proxy to 9050, SOCKS only", bench.Calls.All);
    }

    [Fact]
    public async Task Two_fast_clicks_do_not_start_two_runs()
    {
        await using var bench = new ConnectionBench();
        await Task.WhenAll(bench.ConnectAsync(), bench.ConnectAsync());
        await bench.UntilAsync<ConnectionState.Connected>();
        await bench.ConnectAsync();
        await bench.DisconnectAsync();

        Assert.Single(bench.Engine.Starts);
        Assert.Equal("Off", bench.States[^1]);
    }

    [Fact]
    public async Task A_click_while_connected_is_not_kept_for_later()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await bench.ConnectAsync();
        await bench.DisconnectAsync();

        Assert.Equal(["Connected", "Disconnecting", "Off"], bench.States[^3..]);
        Assert.Single(bench.Engine.Starts);
    }

    [Fact]
    public async Task Disconnecting_is_only_done_when_proxy_and_engine_are_gone()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        await bench.ConnectedAsync();

        var first = bench.DisconnectAsync();
        var second = bench.DisconnectAsync();
        var shot = await bench.UntilAsync(shot => shot is { State: ConnectionState.Disconnecting, SystemProxyOn: false });

        Assert.NotNull(shot.Ports);
        Assert.False(first.IsCompleted || second.IsCompleted);
        gate.SetResult();
        await Task.WhenAll(first, second);
        Assert.Equal(AllUndone, bench.Calls.All[^4..]);
    }

    [Fact]
    public async Task A_click_while_disconnecting_connects_again_once_the_old_run_is_gone()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        await bench.ConnectedAsync();
        var disconnected = bench.DisconnectAsync();
        await bench.ConnectAsync();

        // What is chosen until then counts too.
        Assert.Null(await bench.ApplyAsync(ConnectionBench.OnlyPorts));
        Assert.Single(bench.Engine.Starts);
        gate.SetResult();
        await disconnected.InTimeAsync();
        Assert.Equal(new Coverage.PortOnly(), (await bench.UntilAsync<ConnectionState.Connected>()).Coverage);

        Assert.Equal(["Disconnecting", "Off", "Preparing"], bench.States.SkipWhile(state => state != "Disconnecting").Take(3));
        Assert.Equal(["Tor is gone", "start Tor"], bench.Calls.All.SkipWhile(call => call != "Tor is gone").Take(2));
    }

    /// <summary>The run is over and has not said so yet. In 3.x such a click did nothing.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_click_in_the_moment_of_a_failure_connects_again_unless_the_user_disconnects(bool thenDisconnect)
    {
        await using var bench = new ConnectionBench();
        using var gate = new ManualResetEventSlim();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Engine.Script = session => session.Report(30);

        // A slow page holds up the loop. So the click is in the queue before the news of the end.
        bench.Service.Changed += shot =>
        {
            if (shot.State is not ConnectionState.Connecting { Now.Percent: 30 } || !held.TrySetResult()) return;
            gate.Wait(TimeSpan.FromSeconds(10));
        };
        await bench.ConnectAsync();
        await held.Task.InTimeAsync();
        var clicked = bench.ConnectAsync();
        var applied = bench.Service.ApplyAsync(ConnectionBench.OnlyPorts);
        var disconnected = thenDisconnect ? bench.DisconnectAsync() : Task.CompletedTask;
        bench.Engine.Session.Exit(ReasonCode.ConfigRefused);
        await bench.RunUntilAsync(_ => !bench.AreFilesInUse, step: 0);
        bench.Engine.Script = session => session.Report(100);
        gate.Set();
        await Task.WhenAll(clicked, disconnected);

        if (thenDisconnect)
        {
            Assert.IsType<ConnectionState.Off>(bench.Service.Current.State);
            Assert.Single(bench.Engine.Starts);
        }
        else
        {
            Assert.Equal(new Coverage.PortOnly(), (await bench.UntilAsync<ConnectionState.Connected>()).Coverage);
            Assert.Contains("Failed", bench.States);
            await applied.InTimeAsync();
        }
    }

    [Fact]
    public async Task The_last_click_counts()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        await bench.ConnectedAsync();
        var clicks = Task.WhenAll(bench.DisconnectAsync(), bench.ConnectAsync(), bench.DisconnectAsync());
        gate.SetResult();
        await clicks.InTimeAsync();

        Assert.IsType<ConnectionState.Off>(bench.Service.Current.State);
        Assert.Single(bench.Engine.Starts);
    }

    [Fact]
    public async Task Closing_disconnects_and_takes_no_more_clicks()
    {
        var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        await Task.WhenAll(bench.DisposeAsync().AsTask(), bench.DisposeAsync().AsTask());

        Assert.Equal(AllUndone, bench.Calls.All[^4..]);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => bench.ConnectAsync());
    }

    /// <summary>The program can end while it still starts, and cleans up only then.</summary>
    [Fact]
    public async Task Behind_the_closing_there_is_nothing_left_to_clean_up()
    {
        var bench = new ConnectionBench();
        await bench.DisposeAsync();

        await bench.Service.CleanUpAsync();
    }

    [Fact]
    public async Task A_click_behind_the_closing_does_not_leave_an_engine_behind()
    {
        var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        await bench.ConnectedAsync();
        var closed = bench.DisposeAsync().AsTask();
        await bench.UntilAsync<ConnectionState.Disconnecting>();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => bench.ConnectAsync());
        gate.SetResult();
        await closed.InTimeAsync();
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The window begins like this. A change that it does not hear of would stay wrong on the screen until the next one.</summary>
    [Fact]
    public async Task Whoever_listens_first_and_then_looks_misses_nothing()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            for (var news = 0; news < 200_000; news++) session.Report(30);
            session.Report(100);
        };
        await bench.ConnectAsync();

        // On a thread of its own beside the loop, and each time a little later, to meet the moment of a change.
        var (looks, missed) = await Task.Run(() =>
        {
            var (looks, missed) = (0, 0);
            for (; bench.Service.Current.State is not ConnectionState.Connected; looks++)
            {
                var first = 0L;
                void Hear(Snapshot shot) => Interlocked.CompareExchange(ref first, shot.Version, 0);
                bench.Service.Changed += Hear;
                var seen = bench.Service.Current.Version;
                SpinWait.SpinUntil(() => Interlocked.Read(ref first) != 0 || bench.Service.Current.State is ConnectionState.Connected);
                bench.Service.Changed -= Hear;
                if (Interlocked.Read(ref first) > seen + 1) missed++;
                Thread.SpinWait(looks % 40);
            }

            return (looks, missed);
        }).InTimeAsync();

        Assert.True(missed == 0, $"{missed} of {looks} have missed a change");
    }

    [Fact]
    public async Task A_listener_that_fails_does_not_stop_the_others()
    {
        await using var bench = new ConnectionBench();
        bench.Service.Changed += _ => throw new InvalidOperationException("broken page");
        var last = Snapshot.Off;
        bench.Service.Changed += shot => last = shot;
        await bench.ConnectedAsync();
        await bench.DisconnectAsync();

        Assert.Same(bench.Service.Current, last);
        Assert.Contains(bench.Log, line => line.Contains("broken page", StringComparison.Ordinal));
    }
}
