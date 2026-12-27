using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Connecting;

/// <summary>The program with the rights itself: a version without it, and its end while the app goes on.</summary>
public sealed class ConnectionHelperTests
{
    private static readonly Reason HasEnded = new(ReasonCode.TunnelStopped, "The helper has ended.");

    /// <summary>Nobody is asked for rights for something that then does not come, and what stands goes on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tunnel_that_this_version_does_not_have_is_said_before_anything_happens(bool isConnected)
    {
        await using var bench = new ConnectionBench { NoTunnel = new Reason(ReasonCode.NotInThisVersion, "The tunnel") };
        if (isConnected) await bench.ConnectedAsync();
        var before = bench.Calls.All;

        Assert.Equal(ReasonCode.NotInThisVersion, bench.Service.WhyNot(ConnectionBench.Blocked)?.Code);
        Assert.Null(bench.Service.WhyNot(ConnectionBench.Request));
        if (isConnected) Assert.Equal(ReasonCode.NotInThisVersion, (await bench.ApplyAsync(ConnectionBench.Blocked))?.Code);
        else Assert.Equal(ReasonCode.NotInThisVersion, (await bench.FailedAsync(ConnectionBench.Blocked)).Code);

        Assert.Equal(isConnected, bench.Service.Current.State is ConnectionState.Connected);
        Assert.DoesNotContain(bench.Calls.All[before.Length..], call => call != "check traffic");
    }

    /// <summary>A broken network without a word was the worst of it (3.13).</summary>
    [Fact]
    public async Task A_helper_that_ends_takes_the_connection_with_it_and_the_block_stays()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync(ConnectionBench.Blocked);
        bench.Helper.Lose(HasEnded);

        Assert.Equal(HasEnded, await bench.FailureAsync());
        Assert.True(bench.Service.Current.TrafficBlocked);

        // The next connect needs the rights again, and gets a helper with them.
        await bench.ConnectAsync(ConnectionBench.Blocked);
        await bench.UntilConnectedAsync(2);
        Assert.Equal(2, bench.Calls.All.Count(call => call == "ask for rights"));
    }

    /// <summary>Somebody goes back to the browser alone, the helper ends meanwhile, and nobody has noticed.</summary>
    [Fact]
    public async Task After_the_end_of_the_helper_the_user_is_asked_again()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Request));
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.NotApplicable });

        bench.Helper.Lose(HasEnded);
        Assert.Null(await bench.ApplyAsync(ConnectionBench.Whole));

        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes });
        Assert.Equal(2, bench.Calls.All.Count(call => call == "ask for rights"));
        Assert.Single(bench.Engine.Starts);
    }
}
