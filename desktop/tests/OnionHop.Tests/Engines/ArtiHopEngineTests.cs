using System.Net;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>Against a stand-in for ArtiHop that is a program of its own.</summary>
public sealed class ArtiHopEngineTests : SessionTests
{
    private string Config => Path.Combine(Bench.Folders.Data, "artihop.toml");

    [Fact]
    public async Task It_connects_and_tells_how_far_it_is()
    {
        var session = await Bench.StartArtiHopAsync();
        var seen = new List<int>();
        await foreach (var progress in session.Progress.WithCancellation(Cancel))
        {
            seen.Add(progress.Percent);
            if (progress.Percent == 100) break;
        }

        Assert.Equal([5, 15, 45, 95, 100], seen);
        await session.DisposeAsync();
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "OnionHop has ended it"), await session.Exited);
        await EngineBench.UntilAsync(() => Bench.Running() == 0);
        Assert.False(File.Exists(Config));
    }

    [Fact]
    public async Task Exit_and_route_change_while_it_runs()
    {
        var session = await Bench.StartArtiHopAsync();
        await EngineBench.ReachesAsync(session, 100);
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Country("de"), Cancel));
        Assert.Null(await session.ChangeExitAsync(null, Cancel));
        Assert.Null(await session.TakeNewRouteAsync(Cancel));
        Assert.Equal(new Reason(ReasonCode.ConfigRefused, "ERR not a two-letter country code or auto"), await session.ChangeExitAsync(new RelayPin.Country("zz"), Cancel));
        Assert.Equal(ReasonCode.CountryHasNoExit, (await session.ChangeExitAsync(new RelayPin.Country("aq"), Cancel))!.Code);
        await EngineBench.UntilAsync(() => Bench.Log.Contains("ArtiHop: INFO artihop::control: EXITCOUNTRY zz"));
        Assert.Equal(["EXITCOUNTRY de", "EXITCOUNTRY auto", "NEWNYM", "EXITCOUNTRY zz"], Bench.Log.Where(line => line.Contains("control: ", StringComparison.Ordinal)).Select(line => line.Split("control: ")[1]).Where(line => !line.StartsWith("control", StringComparison.Ordinal)));
    }

    /// <summary>Home then shows one block and no invented stops, and a watcher that needs more starts it again.</summary>
    [Fact]
    public async Task What_it_cannot_do_it_says()
    {
        Assert.Equal(EngineCapabilities.Bridges | EngineCapabilities.ExitCountry | EngineCapabilities.NewRoute, Bench.ArtiHop.Can);
        var session = await Bench.StartArtiHopAsync();
        Assert.Equal(RouteKnowledge.EngineDoesNotTell, (await session.ReadRouteAsync(Cancel)).Knowledge);
        Assert.Null(await session.ReadTrafficAsync(Cancel));
        Assert.NotNull(await session.SetNetworkAsync(enabled: false, Cancel));
        Assert.NotNull(await session.TakeNewRouteOfAsync("token", Cancel));
        Assert.NotNull(await session.ChangeBridgesAsync([Starts.Obfs4], Cancel));
        Assert.Equal(ReasonCode.PinnedExitUnavailable, (await session.ChangeExitAsync(new RelayPin.Relay(Starts.Print), Cancel))!.Code);
    }

    /// <summary>Never left out without a word: the user would think that it is done.</summary>
    [Fact]
    public async Task A_choice_that_it_does_not_know_stops_the_start()
    {
        var start = Starts.Direct(Bench.Port);
        Assert.Equal(ReasonCode.UpstreamProxyFailed, await RefusedAsync(start.Behind(UpstreamProxyKind.Socks5)));
        Assert.Equal(ReasonCode.PinnedFirstRelayUnavailable, await RefusedAsync(start with { Route = new RouteChoice(new RelayPin.Country("de"), null) }));
        Assert.Equal(ReasonCode.PinnedExitUnavailable, await RefusedAsync(start with { Route = new RouteChoice(null, new RelayPin.Relay(Starts.Print)) }));
        Assert.Equal(ReasonCode.ConfigRefused, await RefusedAsync(start with { Share = new LanShare(IPAddress.Parse("192.0.2.4")) }));
        Assert.Equal(ReasonCode.CountryHasNoExit, await RefusedAsync(start.Exit("aq")));
        File.Delete(Bench.Transport);
        Assert.Equal(ReasonCode.TransportDidNotStart, await RefusedAsync(start.With(Starts.Obfs4)));

        async Task<ReasonCode> RefusedAsync(EngineStart start) => (await Assert.ThrowsAsync<ReasonException>(() => Bench.StartArtiHopAsync(start))).Reason.Code;
    }

    /// <summary>Its memory of the old bridges does not fit new ones, and one half without the other makes it stop (3.12).</summary>
    [Fact]
    public async Task With_bridges_state_and_cache_are_cleared_together()
    {
        var data = Bench.Folders.Data;
        for (var i = 0; i < 2; i++)
        {
            foreach (var start in new[] { Starts.Direct(Bench.Port), Starts.Direct(Bench.Port).With(Starts.Obfs4) })
            {
                var session = await Bench.StartArtiHopAsync(start);
                await EngineBench.ReachesAsync(session, 100);
                await session.DisposeAsync();
            }
        }

        Assert.Equal("xx", await File.ReadAllTextAsync(Path.Combine(data, "artihop", "state", "starts"), Cancel));
        Assert.Equal("xx", await File.ReadAllTextAsync(Path.Combine(data, "artihop", "cache", "starts"), Cancel));
        Assert.Equal("x", await File.ReadAllTextAsync(Path.Combine(data, "artihop-bridges", "state", "starts"), Cancel));
        Assert.Equal("x", await File.ReadAllTextAsync(Path.Combine(data, "artihop-bridges", "cache", "starts"), Cancel));
    }

    [Fact]
    public async Task Its_own_end_has_a_reason()
    {
        var session = await Bench.StartArtiHopAsync(null, "WARN artihop::tor_client: bootstrap is blocked blockage=\"Clock is skewed.\"", "Error: failed to bootstrap the Tor client", "exit 3");
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "It ended with code 3. Error: failed to bootstrap the Tor client"), await session.Exited.WaitAsync(FakeTorLab.Patience, Cancel));
        Assert.Contains(await session.Progress.ToListAsync(Cancel), progress => progress.Problem?.Code == ReasonCode.ClockWrong);
        Assert.Equal(ReasonCode.EngineStopped, (await session.TakeNewRouteAsync(Cancel))!.Code);
        Assert.False(File.Exists(Config));
    }

    /// <summary>The port for commands opens only at the end of the start.</summary>
    [Fact]
    public async Task A_question_that_comes_too_early_ends_with_ArtiHop()
    {
        // The clock stands still, so the time limit of the question does not end it.
        await using var bench = new EngineBench(new FakeTimeProvider());
        var session = await bench.StartArtiHopAsync(null, "INFO artihop::tor_client: bootstrap progress: 15%: fetching a consensus percent=15");
        var asked = session.TakeNewRouteAsync(Cancel);
        await session.DisposeAsync();
        Assert.Equal(ReasonCode.EngineStopped, (await asked.WaitAsync(FakeTorLab.Patience, Cancel))!.Code);
    }

    [Fact]
    public async Task Only_the_user_reads_the_file_with_the_bridges_98()
    {
        await Bench.StartArtiHopAsync(Starts.Direct(Bench.Port).With(Starts.Obfs4));
        Assert.Contains("SECRETCERT", await File.ReadAllTextAsync(Config, Cancel), StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Config));
    }
}
