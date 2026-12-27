using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Connecting;

/// <summary>How a connection ends: by the user, by a time limit, by the engine.</summary>
public sealed class ConnectionEndTests
{
    private static readonly string[] TorUndone = ["stop Tor", "Tor is gone"];
    private static readonly string[] AllUndone = ["restore proxy", "proxy is as before", .. TorUndone];

    public enum Moment
    {
        StartingTheEngine,
        Bootstrapping,
        CheckingTraffic,
        SettingTheProxy,
        Connected,
    }

    public static TheoryData<Moment> Moments => [.. Enum.GetValues<Moment>()];

    public static TheoryData<Moment> MomentsWithAnEngine => [Moment.Bootstrapping, Moment.CheckingTraffic, Moment.SettingTheProxy];

    [Theory]
    [MemberData(nameof(Moments))]
    public async Task A_cancel_at_every_step_ends_in_off_with_everything_undone(Moment moment)
    {
        await using var bench = new ConnectionBench();
        await StopAtAsync(bench, moment);

        await bench.DisconnectAsync();

        var end = bench.Service.Current;
        Assert.Equal(Snapshot.Off with { Version = end.Version }, end);
        Assert.Equal("Disconnecting", bench.States[^2]);
        Assert.Equal((false, false), (bench.Network.HasListeners, bench.Helper.HasListeners));
        Assert.Equal(UndoneAfter(moment), bench.Calls.All.SkipWhile(call => call is not ("restore proxy" or "stop Tor")));
        var attempt = Assert.Single(bench.Shown.Last(shot => !shot.Attempts.IsEmpty).Attempts);
        Assert.Equal(moment is Moment.SettingTheProxy or Moment.Connected ? AttemptResult.Works : AttemptResult.Canceled, attempt.Result);
    }

    [Fact]
    public async Task A_cancel_after_a_failure_only_clears_the_page()
    {
        await using var bench = new ConnectionBench();
        bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic));
        await bench.FailedAsync();
        var calls = bench.Calls.All;

        await bench.DisconnectAsync();

        Assert.Equal(["Failed", "Off"], bench.States[^2..]);
        Assert.Equal(calls, bench.Calls.All);
    }

    [Theory]
    [InlineData(Moment.StartingTheEngine, ReasonCode.EngineStopped)]
    [InlineData(Moment.CheckingTraffic, ReasonCode.NoTraffic)]
    [InlineData(Moment.SettingTheProxy, ReasonCode.SystemProxyNotSet)]
    public async Task A_time_limit_inside_a_step_is_not_a_cancel_by_the_user(Moment moment, ReasonCode reason) // (#65)
    {
        await using var bench = new ConnectionBench();
        static Task<Reason?> TimeIsUp(CancellationToken cancel) => throw new TaskCanceledException();
        if (moment == Moment.StartingTheEngine) bench.Engine.OnStart = TimeIsUp;
        if (moment == Moment.CheckingTraffic) bench.OnCheck = TimeIsUp;
        if (moment == Moment.SettingTheProxy) bench.Proxy.OnSet = TimeIsUp;

        Assert.Equal(reason, (await bench.FailedAsync()).Code);
        Assert.Equal(UndoneAfter(moment), bench.Calls.All.SkipWhile(call => call is not ("restore proxy" or "stop Tor")));
    }

    [Fact]
    public async Task Only_the_user_cancels_whatever_a_step_says() // (#65)
    {
        await using var bench = new ConnectionBench();
        bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.Canceled));

        Assert.Equal(ReasonCode.Internal, (await bench.FailedAsync()).Code);
        Assert.Equal(TorUndone, bench.Calls.All[^2..]);
    }

    [Theory]
    [InlineData(0, 30, ReasonCode.NothingAnswered)]
    [InlineData(5, 30, ReasonCode.NoConnectionToBridge)]
    [InlineData(14, 90, ReasonCode.HandshakeNotFinished)]
    [InlineData(30, 90, ReasonCode.DownloadStalled)]
    public async Task A_try_that_takes_too_long_names_the_step_where_it_stopped(int percent, int seconds, ReasonCode reason) // (#89)
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(percent);
        await bench.ConnectAsync();
        await bench.Engine.Followed;
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now: var now } && now.Percent == percent);
        bench.Time.Advance(TimeSpan.FromSeconds(seconds));

        var isOver = await bench.UntilAsync(shot => shot is { State: ConnectionState.Failed } or { Attempts.Length: > 1 });
        var first = isOver.Attempts[0];

        Assert.Equal((reason, TimeSpan.FromSeconds(seconds)), (first.Reason?.Code, first.Elapsed));
        Assert.Equal(TorUndone, bench.Calls.All.SkipWhile(call => call != "stop Tor").Take(2));
    }

    [Fact]
    public async Task A_time_set_by_the_user_is_exact()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(5);
        await bench.ConnectAsync(ConnectionBench.Request with { Expert = ConnectionBench.Request.Expert with { TimePerTry = TimeSpan.FromMinutes(5) } });
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 5 });
        bench.Time.Advance(TimeSpan.FromSeconds(299));
        bench.Engine.Session.Report(6);
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now: { Percent: 6, Elapsed.TotalSeconds: 299 } });
        bench.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(ReasonCode.NoConnectionToBridge, (await bench.FailureAsync()).Code);
    }

    /// <summary>Otherwise somebody with a slow line, who gets there in three minutes, never gets there.</summary>
    [Fact]
    public async Task A_try_that_still_moves_gets_more_time()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session => session.Report(15);
        await bench.ConnectAsync(ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4));
        for (var percent = 16; percent < 20; percent++)
        {
            await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now: { } now } && now.Percent == percent - 1);
            await bench.RunForAsync(45);
            bench.Engine.Session.Report(percent);
        }

        bench.Engine.Session.Report(100);

        Assert.Single((await bench.UntilAsync<ConnectionState.Connected>()).Attempts);
    }

    /// <summary>Also a slow start of the engine is part of the time that the user has set.</summary>
    [Fact]
    public async Task A_slow_start_and_the_tries_to_get_in_share_the_time_of_the_user()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.OnStart = cancel => Task.Delay(TimeSpan.FromSeconds(30), bench.Time, cancel);
        bench.Engine.Script = session => session.Report(5);
        await bench.ConnectAsync(ConnectionBench.Request with { Expert = ConnectionBench.Request.Expert with { TimePerTry = TimeSpan.FromSeconds(40) } });

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed);

        Assert.InRange(Assert.Single(shot.Attempts).Elapsed.TotalSeconds, 40, 45);
    }

    [Fact]
    public async Task An_engine_that_never_starts_does_not_hold_up_the_connect()
    {
        await using var bench = new ConnectionBench();
        var starts = new TaskCompletionSource();
        bench.Engine.OnStart = cancel =>
        {
            starts.SetResult();
            return ConnectionBench.HangAsync(cancel);
        };
        await bench.ConnectAsync(ConnectionBench.Request with { Expert = ConnectionBench.Request.Expert with { TimePerTry = TimeSpan.FromSeconds(20) } });
        await starts.Task;
        bench.Time.Advance(TimeSpan.FromSeconds(20));

        Assert.Equal((ReasonCode.EngineStopped, 20), ((await bench.FailureAsync()).Code, Assert.Single(bench.Service.Current.Attempts).Elapsed.TotalSeconds));
    }

    /// <summary>Tor begins to count anew when it loses its network for a moment. On the page that would look like a step back.</summary>
    [Fact]
    public async Task The_percent_of_a_try_never_falls()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Report(50);
            session.Report(10);
            session.Report(55);
        };
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 55 });

        int[] shown = [.. bench.Shown.Select(shot => shot.State).OfType<ConnectionState.Connecting>().Select(state => state.Now.Percent)];
        Assert.Equal(shown.Order(), shown);
    }

    [Fact]
    public async Task What_the_engine_complains_about_last_is_the_reason()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Report(5, ReasonCode.NothingGetsOut);
            session.Report(20);
            session.Report(25, ReasonCode.ClockWrong);
        };
        await bench.ConnectAsync();
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 25 });
        bench.Time.Advance(TimeSpan.FromSeconds(90));

        Assert.Equal(ReasonCode.ClockWrong, (await bench.FailureAsync()).Code);
    }

    [Fact]
    public async Task A_complaint_that_has_passed_is_not_the_reason()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.Script = session =>
        {
            session.Report(5, ReasonCode.NothingGetsOut);
            session.Report(20);
        };
        await bench.ConnectAsync();

        await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 10);

        Assert.Equal(ReasonCode.DownloadStalled, (await bench.FailureAsync()).Code);
    }

    [Theory]
    [MemberData(nameof(MomentsWithAnEngine))]
    public async Task An_engine_that_ends_before_the_connection_stands_is_a_failure_with_its_reason(Moment moment) // (#81)
    {
        await using var bench = new ConnectionBench();
        await StopAtAsync(bench, moment);
        bench.Engine.Session.Exit(ReasonCode.PortBusy);

        Assert.Equal(ReasonCode.PortBusy, (await bench.FailureAsync()).Code);
        Assert.Equal(UndoneAfter(moment), bench.Calls.All.SkipWhile(call => call is not ("restore proxy" or "stop Tor")));
        Assert.Equal((false, false, null), (bench.Service.Current.SystemProxyOn, bench.Service.Current.CleanUpNeeded, bench.Service.Current.Ports));
    }

    [Fact]
    public async Task An_engine_that_does_not_start_is_a_failure_with_its_reason()
    {
        await using var bench = new ConnectionBench();
        bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineMissing));

        Assert.Equal(ReasonCode.EngineMissing, (await bench.FailedAsync()).Code);
        Assert.Equal(["start Tor"], bench.Calls.All);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_step_goes_on_while_its_change_is_undone(bool byUser)
    {
        await using var bench = new ConnectionBench();
        var started = new TaskCompletionSource();
        var gate = new TaskCompletionSource();
        bench.Proxy.OnSet = async _ =>
        {
            started.SetResult();
            await gate.Task; // Does not listen to the cancel, as a call of the system does.
            bench.Calls.Add("proxy is set");
            return null;
        };
        await bench.ConnectAsync();
        await started.Task;
        if (!byUser) bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        var disconnected = byUser ? bench.DisconnectAsync() : bench.FailureAsync();
        await Task.Delay(50, TestContext.Current.CancellationToken); // Time for an undo that would be too early.
        gate.SetResult();
        await disconnected;

        Assert.Equal(["proxy is set", .. AllUndone], bench.Calls.All[^5..]);
        Assert.DoesNotContain("Connected", bench.States);
    }

    [Fact]
    public async Task After_a_cancel_no_further_step_begins()
    {
        await using var bench = new ConnectionBench();
        var started = new TaskCompletionSource();
        var gate = new TaskCompletionSource();
        bench.OnCheck = async _ =>
        {
            started.SetResult();
            await gate.Task; // Does not listen to the cancel and goes well.
            return null;
        };
        await bench.ConnectAsync();
        await started.Task;
        var disconnected = bench.DisconnectAsync();
        await bench.UntilAsync<ConnectionState.Disconnecting>();
        gate.SetResult();
        await disconnected;

        Assert.Equal(["start Tor", "check traffic", .. TorUndone], bench.Calls.All);
    }

    [Fact]
    public async Task News_that_were_under_way_at_the_cancel_do_not_bring_back_an_old_state()
    {
        await using var bench = new ConnectionBench();
        using var gate = new ManualResetEventSlim();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bench.Engine.Script = session => session.Report(30);
        bench.OnCheck = cancel =>
        {
            checking.SetResult();
            return ConnectionBench.HangAsync(cancel);
        };

        // A slow page holds up the loop. So the cancel is in the queue first, and the news of the run come behind it.
        bench.Service.Changed += shot =>
        {
            if (shot.State is not ConnectionState.Connecting { Now.Percent: 30 }) return;
            held.TrySetResult();
            gate.Wait(TimeSpan.FromSeconds(10));
        };
        await bench.ConnectAsync();
        await held.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var disconnected = bench.DisconnectAsync();
        bench.Engine.Session.Report(100);
        await checking.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        gate.Set();
        await disconnected;

        Assert.Equal(["Preparing", "Connecting", "Disconnecting", "Off"], bench.States);
    }

    [Fact]
    public async Task An_undo_that_fails_does_not_stop_the_next_one_and_is_told()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.OnRestore = () => throw new IOException("in use");
        await bench.ConnectedAsync();
        await bench.DisconnectAsync();

        Assert.Equal(["restore proxy", .. TorUndone], bench.Calls.All[^3..]);
        Assert.Equal((true, true), (bench.Service.Current.SystemProxyOn, bench.Service.Current.CleanUpNeeded));
        Assert.Contains(bench.Log, line => line.Contains("system proxy", StringComparison.Ordinal));
        Assert.IsType<ConnectionState.Off>(bench.Service.Current.State);

        // The next connection, which has nothing to do with the proxy and ends well, does not make up for it.
        await bench.ConnectedAsync(ConnectionBench.OnlyPorts);
        await bench.DisconnectAsync();
        Assert.True(bench.Service.Current.CleanUpNeeded);
    }

    [Fact]
    public async Task An_undo_that_blocks_does_not_keep_the_next_click_waiting()
    {
        await using var bench = new ConnectionBench();
        using var gate = new ManualResetEventSlim();
        var inTime = false;
        bench.Proxy.OnRestore = () =>
        {
            inTime = gate.Wait(TimeSpan.FromSeconds(3));
            return Task.CompletedTask;
        };
        await bench.ConnectedAsync();
        var disconnected = bench.DisconnectAsync();
        await bench.ConnectAsync();

        gate.Set();
        await disconnected;
        Assert.True(inTime);
    }

    [Fact]
    public async Task While_a_failure_is_undone_nothing_says_connected_and_a_click_is_kept()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Engine.OnStop = () => gate.Task;
        bench.Proxy.OnSet = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.SystemProxyNotSet));
        await bench.ConnectAsync();
        await bench.UntilAsync<ConnectionState.Disconnecting>();
        bench.Proxy.OnSet = _ => Task.FromResult<Reason?>(null);
        await bench.ConnectAsync();
        gate.SetResult();
        await bench.UntilAsync<ConnectionState.Connected>();

        Assert.Equal(["Checking", "Disconnecting", "Failed", "Preparing", "Connecting", "Checking", "Connected"], bench.States[^7..]);
    }

    [Fact]
    public async Task An_unknown_error_is_a_failure_and_the_next_click_works()
    {
        await using var bench = new ConnectionBench();
        bench.OnCheck = _ => throw new InvalidOperationException("with a private address");
        var reason = await bench.FailedAsync();
        bench.OnCheck = _ => Task.FromResult<Reason?>(null);

        Assert.Equal(new Reason(ReasonCode.Internal, "InvalidOperationException"), reason);
        Assert.Equal(AttemptResult.Works, Assert.Single((await bench.ConnectedAsync()).Attempts).Result);
    }

    [Fact]
    public async Task A_step_that_fails_on_the_cancel_does_not_stop_the_undo()
    {
        await using var bench = new ConnectionBench();
        var checking = new TaskCompletionSource();
        bench.OnCheck = cancel =>
        {
            cancel.Register(() => throw new InvalidOperationException("already gone"));
            checking.SetResult();
            return ConnectionBench.HangAsync(cancel);
        };
        await bench.ConnectAsync();
        await checking.Task;
        await bench.DisconnectAsync();

        Assert.Equal("Off", bench.States[^1]);
        Assert.Equal(TorUndone, bench.Calls.All[^2..]);
        Assert.Contains(bench.Log, line => line.Contains("already gone", StringComparison.Ordinal));
    }

    /// <summary>Connects and comes back when the connection hangs in this step.</summary>
    private static async Task StopAtAsync(ConnectionBench bench, Moment moment)
    {
        var reached = new TaskCompletionSource();
        async Task<Reason?> Hang(CancellationToken cancel)
        {
            reached.TrySetResult();
            return await ConnectionBench.HangAsync(cancel);
        }

        if (moment == Moment.StartingTheEngine) bench.Engine.OnStart = Hang;
        if (moment == Moment.Bootstrapping) bench.Engine.Script = session => session.Report(40);
        if (moment == Moment.CheckingTraffic) bench.OnCheck = Hang;
        if (moment == Moment.SettingTheProxy) bench.Proxy.OnSet = Hang;

        await bench.ConnectAsync();
        await (moment switch
        {
            Moment.Bootstrapping => bench.UntilAsync(shot => shot.State is ConnectionState.Connecting { Now.Percent: 40 }),
            Moment.Connected => bench.UntilAsync<ConnectionState.Connected>(),
            _ => reached.Task.WaitAsync(TimeSpan.FromSeconds(10)),
        });
    }

    private static string[] UndoneAfter(Moment moment) => moment switch
    {
        Moment.StartingTheEngine => [],
        Moment.Bootstrapping or Moment.CheckingTraffic => TorUndone,
        _ => AllUndone,
    };
}
