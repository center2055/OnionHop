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
        await bench.RunUntilAsync(_ => bench.Proxy.State == ours, most: 10);
        Assert.Equal((true, ConnectionNotices.None), (bench.Service.Current.SystemProxyOn, bench.Service.Current.Notices));

        bench.Proxy.State = Nothing;
        var shot = await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway, most: 10);
        Assert.Equal((false, Nothing), (shot.SystemProxyOn, bench.Proxy.State));

        // The user sets it by hand, or the other program gives it back.
        bench.Proxy.State = ours;
        await bench.RunUntilAsync(shot => shot is { Notices: ConnectionNotices.None, SystemProxyOn: true }, most: 10);
    }

    [Fact]
    public async Task The_proxy_of_somebody_else_is_never_changed_and_the_user_is_told() // (3.13)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Proxy.State = OfCompany;

        await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway, most: 10);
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

        await bench.RunUntilAsync(shot => shot.Notices == ConnectionNotices.SystemProxyTakenAway, most: 20);
        Assert.Equal(2, fails);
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
        await bench.DisconnectAsync();

        Assert.Equal(["start Tor", "check traffic", "stop Tor", "Tor is gone"], bench.Calls.All);
        Assert.Equal(ConnectionNotices.None, bench.Service.Current.Notices);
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
        await isClean;
        await bench.UntilAsync<ConnectionState.Connected>();
        Assert.Equal(["restore proxy", "proxy is as before", "start Tor"], bench.Calls.All[..3]);

        await bench.Service.CleanUpAsync();

        Assert.Single(bench.Calls.All, call => call == "restore proxy");
        Assert.True(bench.Service.Current.SystemProxyOn);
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
