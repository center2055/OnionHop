using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tests.Connecting;

namespace OnionHop.Tests.Covering;

/// <summary>The proxy of the system during a whole connection, and what happens when somebody else changes it.</summary>
public sealed class SystemProxyKeeperTests
{
    private static readonly ProxyState Nothing = new(null, null, null), OfCompany = new("proxy.example:3128", null, null), Old = new("127.0.0.1:9081", "127.0.0.1:9051", null);

    [Fact]
    public async Task A_proxy_that_got_lost_is_put_back_once_and_after_that_the_user_is_told() // (3.7.5)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var ours = bench.Proxy.State;

        bench.Proxy.State = Nothing;
        await bench.RunUntilAsync(_ => bench.Proxy.State == ours);
        Assert.Equal((true, ConnectionNotices.None), (bench.Service.Current.SystemProxyOn, bench.Service.Current.Notices));

        bench.Proxy.State = Nothing;
        var shot = await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway);
        Assert.Equal((false, Nothing), (shot.SystemProxyOn, bench.Proxy.State));

        // The user sets it by hand, or the other program gives it back.
        bench.Proxy.State = ours;
        await bench.RunUntilAsync(shot => shot is { Notices: ConnectionNotices.None, SystemProxyOn: true });

        // Whoever chooses this way anew wants it, so that counts from the start.
        Assert.Null(await bench.ApplyAsync(ConnectionBench.OnlyPorts));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: false });
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Request));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: true });
        ours = bench.Proxy.State;
        bench.Proxy.State = Nothing;
        await bench.RunUntilAsync(_ => bench.Proxy.State == ours);
    }

    [Fact]
    public async Task A_proxy_that_got_lost_and_cannot_be_put_back_is_told()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var looks = 0;
        var looksUntilTold = new TaskCompletionSource<int>();
        bench.Proxy.OnRead = () =>
        {
            if (bench.Proxy.State == Nothing) looks++;
            return Task.CompletedTask;
        };
        bench.Service.Changed += now =>
        {
            if (now.Notices == ConnectionNotices.SystemProxyTakenAway) looksUntilTold.TrySetResult(looks);
        };
        bench.Proxy.OnSet = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.SystemProxyNotSet));
        bench.Proxy.State = Nothing;

        var shot = await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway);

        Assert.Equal(1, await looksUntilTold.Task.InTimeAsync());
        Assert.False(shot.SystemProxyOn);
        Assert.IsType<ConnectionState.Connected>(shot.State);
    }

    [Fact]
    public async Task The_proxy_of_somebody_else_is_never_changed_and_the_user_is_told() // (3.13)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Proxy.State = OfCompany;

        await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway);
        await bench.RunForAsync(30);

        Assert.Equal(OfCompany, bench.Proxy.State);
        Assert.Single(bench.Calls.All, call => call.StartsWith("set proxy", StringComparison.Ordinal));
        Assert.IsType<ConnectionState.Connected>(bench.Service.Current.State);
    }

    [Fact]
    public async Task A_system_that_does_not_answer_once_is_asked_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var fails = 0;
        bench.Proxy.OnRead = () => ++fails == 1 ? throw new IOException("busy") : Task.CompletedTask;
        bench.Proxy.State = OfCompany;

        await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway);
        Assert.True(fails > 1);
    }

    /// <summary>On a server nothing follows such a setting. Tor is there all the same, and every program has to be told the ports.</summary>
    [Fact]
    public async Task Without_a_desktop_the_connection_stands_and_says_that_no_proxy_was_set()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.State = null;

        var shot = await bench.ConnectedAsync();
        Assert.Equal((false, ConnectionNotices.NoDesktop), (shot.SystemProxyOn, shot.Notices));
        await bench.RunForAsync(11);
        Assert.Null(await bench.ApplyAsync(ConnectionBench.OnlyPorts));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Notices: ConnectionNotices.None });
        await bench.DisconnectAsync();

        Assert.DoesNotContain(bench.Calls.All, call => call.Contains("proxy", StringComparison.Ordinal));
    }

    /// <summary>A crashed OnionHop leaves a proxy behind which nobody answers, so no website opens in any mode.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task The_other_modes_remove_only_the_proxy_of_an_OnionHop_that_is_gone(bool isRunning, bool isRemoved) // (3.7.5, 3.13)
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.State = Old;
        if (isRunning) bench.ListeningPorts.Add(9051);
        await bench.ConnectedAsync(ConnectionBench.OnlyPorts);

        Assert.Equal(isRemoved ? Nothing : Old, bench.Proxy.State);
        Assert.False(bench.Service.Current.SystemProxyOn);
    }

    [Fact]
    public async Task At_the_start_of_the_program_the_proxy_of_the_last_time_is_put_back()
    {
        await using var bench = new ConnectionBench();
        await bench.Service.CleanUpAsync();

        Assert.Equal(["restore proxy", "proxy is as before"], bench.Calls.All);
        Assert.IsType<ConnectionState.Off>(bench.Service.Current.State);
    }

    /// <summary>A click right after the start must not set a proxy that the clean-up then takes away.</summary>
    [Fact]
    public async Task A_connect_waits_for_the_clean_up_and_a_clean_up_leaves_a_connection_alone()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Proxy.OnRestore = () => gate.Task;
        var isClean = bench.Service.CleanUpAsync();
        await bench.ConnectAsync();
        Assert.DoesNotContain("start Tor", bench.Calls.All);
        gate.SetResult();
        await isClean.InTimeAsync();
        await bench.UntilAsync<ConnectionState.Connected>();
        Assert.Equal(["restore proxy", "proxy is as before", "start Tor"], bench.Calls.All[..3]);

        await bench.Service.CleanUpAsync();

        Assert.Single(bench.Calls.All, call => call == "restore proxy");
        Assert.True(bench.Service.Current.SystemProxyOn);
    }

    /// <summary>The command line connects right after it, and took the "off" that came late for the end of its connection.</summary>
    [Fact]
    public async Task The_end_of_the_clean_up_is_shown_before_it_is_told()
    {
        await using var bench = new ConnectionBench();
        var gate = new TaskCompletionSource();
        bench.Proxy.OnRestore = () => gate.Task;
        var isClean = bench.Service.CleanUpAsync();
        var (shown, shownLate) = (0, 0);
        bench.Service.Changed += _ =>
        {
            shown++;
            if (isClean.IsCompleted) shownLate++;
        };
        gate.SetException(new IOException("in use"));
        await isClean.InTimeAsync();

        // The answer comes from the same loop, so nothing of the clean-up is left when it is here.
        await bench.ApplyAsync(ConnectionBench.Request);
        Assert.True(shown > 0);
        Assert.Equal(0, shownLate);
    }

    /// <summary>The tool of the system that is asked can hang or be gone.</summary>
    [Fact]
    public async Task A_setting_that_cannot_be_read_only_stops_the_way_that_needs_it()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.OnRead = () => throw new IOException("busy");
        Assert.Equal(new Reason(ReasonCode.SystemProxyNotSet, "busy"), await bench.FailedAsync());

        await bench.ConnectedAsync(ConnectionBench.OnlyPorts);
        Assert.Contains(bench.Log, line => line.Contains("busy", StringComparison.Ordinal));
    }

    /// <summary>Our ports are still open, so whatever follows the old proxy goes through Tor. The end tries it once more.</summary>
    [Fact]
    public async Task A_proxy_that_stays_when_the_user_takes_another_way_does_not_end_the_connection()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Proxy.OnRestore = () => throw new IOException("in use");
        Assert.Null(await bench.ApplyAsync(ConnectionBench.OnlyPorts));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Coverage: Coverage.PortOnly });
        await bench.RunForAsync(2);
        Assert.True(bench.Service.Current is { State: ConnectionState.Connected, SystemProxyOn: true });

        bench.Proxy.OnRestore = () => Task.CompletedTask;
        await bench.DisconnectAsync();
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
    }

    [Fact]
    public async Task What_could_not_be_put_back_is_told_until_it_is()
    {
        await using var bench = new ConnectionBench();
        bench.Proxy.OnRestore = () => throw new IOException("in use");
        await bench.ConnectedAsync();
        await bench.DisconnectAsync();
        await bench.Service.CleanUpAsync();
        Assert.Equal((true, true), (bench.Service.Current.SystemProxyOn, bench.Service.Current.CleanUpNeeded));

        bench.Proxy.OnRestore = () => Task.CompletedTask;
        await bench.Service.CleanUpAsync();

        Assert.Equal((false, false), (bench.Service.Current.SystemProxyOn, bench.Service.Current.CleanUpNeeded));
    }
}
