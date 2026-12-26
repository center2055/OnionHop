using System.Diagnostics;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.Engines;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// The real Tor network, on a machine of GitHub: see ci/real-tor.sh. Everywhere else these are skipped, because they start
/// programs that people may not want to be seen with, and take minutes.
/// </summary>
public sealed class RealTorTests : IAsyncLifetime
{
    private static readonly TimeSpan TimeForDirect = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TimeForBridges = TimeSpan.FromMinutes(3);

    private RealBench _bench = null!;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private EngineStart Direct => Starts.Direct(_bench.Port);

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null, "Needs the real programs, see ci/real-tor.sh.");
        _bench = await RealBench.PrepareAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_bench is not null) await _bench.DisposeAsync();
    }

    [Fact]
    public async Task Directly_a_page_the_route_the_traffic_and_a_new_start_of_the_tunnel()
    {
        var session = await _bench.ConnectAsync(_bench.Classic, Direct, TimeForDirect);
        var seen = await _bench.OpenPageAsync();
        var route = await session.ReadRouteAsync(Cancel);
        RealBench.Say($"route {route.First?.Country} {route.Middle?.Country} {route.Exit?.Country}, the page saw {seen}");
        Assert.Equal(RouteKnowledge.Known, route.Knowledge);
        Assert.NotNull(route.First?.Name);
        Assert.NotNull(route.Middle?.Country);
        Assert.NotNull(route.Exit?.Country);

        Assert.Null(await session.TakeNewRouteAsync(Cancel));
        Assert.Null(await session.ConnectAgainAsync(Cancel));
        await _bench.OpenPageAsync();
        var traffic = await session.ReadTrafficAsync(Cancel);
        Assert.True(traffic?.Down > 10_000 && traffic.Up > 1_000, $"{traffic}");
        await _bench.StopAsync(session);
    }

    /// <summary>WebTunnel too goes through lyrebird (#88). One good try is enough, because public bridges die.</summary>
    [Theory]
    [InlineData(Transport.Obfs4)]
    [InlineData(Transport.WebTunnel)]
    [InlineData(Transport.Snowflake)]
    [InlineData(Transport.Meek)]
    public async Task A_page_through_bridges_88(Transport kind)
    {
        var bridges = RealBench.Bundled(kind);
        var first = bridges.Take(BridgeLimits.PerAttempt).ToArray();
        var second = bridges.Skip(BridgeLimits.PerAttempt).Take(BridgeLimits.PerAttempt).ToArray();
        ITorSession session;
        try
        {
            session = await _bench.ConnectAsync(_bench.Classic, Direct.With([.. first]), TimeForBridges);
        }
        catch (TimeoutException error)
        {
            RealBench.Say(error.Message);
            session = await _bench.ConnectAsync(_bench.Classic, Direct.With([.. second.Length > 0 ? second : first]), TimeForBridges);
        }

        await _bench.OpenPageAsync();
        var route = await session.ReadRouteAsync(Cancel);
        Assert.True(route.FirstIsBridge);
        Assert.Null(route.First);
        Assert.NotNull(route.Exit?.Country);
        await _bench.StopAsync(session);
    }

    /// <summary>Without the words of E4 about one request in ten came out in the old country, so 30 would show it.</summary>
    [Fact]
    public async Task After_a_change_no_request_leaves_in_the_old_country()
    {
        string[] countries = ["de", "nl", "us", "de", "nl", "us", "de"];
        var session = await _bench.ConnectAsync(_bench.Classic, Direct.Exit(countries[0]), TimeForDirect);
        await _bench.OpenPageAsync();
        Assert.Equal(countries[0], (await session.ReadRouteAsync(Cancel)).Exit?.Country, ignoreCase: true);

        var (left, asSeen) = (new List<string>(), 0);
        foreach (var country in countries.Skip(1))
        {
            Assert.Null(await session.ChangeExitAsync(new RelayPin.Country(country), Cancel));
            for (var i = 0; i < 5; i++)
            {
                if (string.Equals(await _bench.OpenPageAsync(), country, StringComparison.OrdinalIgnoreCase)) asSeen++;
                left.Add($"{country} {(await session.ReadRouteAsync(Cancel)).Exit?.Country?.ToLowerInvariant()}");
            }
        }

        RealBench.Say($"{left.Count} requests, for {asSeen} of them the page saw an address of the wanted country");
        Assert.Equal(30, left.Count);
        Assert.All(left, pair => Assert.Equal(pair[..2], pair[3..]));

        Assert.Null(await session.ChangeExitAsync(null, Cancel));
        await _bench.OpenPageAsync();
        await _bench.StopAsync(session);
    }

    /// <summary>Every user of a computer can read the arguments of all programs (#81).</summary>
    [Fact]
    public async Task The_list_of_all_programs_holds_no_bridge_and_no_password_81()
    {
        var bridges = RealBench.Bundled(Transport.Obfs4).Take(BridgeLimits.PerAttempt).ToArray();
        var start = Direct.With([.. bridges]) with { UpstreamProxy = new(UpstreamProxyKind.Socks5, "127.0.0.1", 9, "Jane", "WordThatNobodySees") };
        var secrets = bridges.SelectMany(bridge => bridge.Args.Select(arg => arg.Value).Append(bridge.Host).Append(bridge.Fingerprint!))
            .Where(word => word.Length > 6).Append("WordThatNobodySees").Append("HashedControlPassword").Append("16:").ToList();
        foreach (var engine in new ITorEngine[] { _bench.Classic, _bench.ArtiHop })
        {
            if (engine == _bench.ArtiHop && !Directory.Exists(_bench.Folders.ArtiHop)) continue;
            await using var session = await engine.StartAsync(engine == _bench.ArtiHop ? start with { UpstreamProxy = null } : start, Cancel);
            for (var i = 0; i < 5; i++)
            {
                var programs = await ListProgramsAsync();
                Assert.Contains(engine == _bench.ArtiHop ? "--bridges-config" : "--defaults-torrc", programs, StringComparison.Ordinal);
                Assert.True(!secrets.Exists(secret => programs.Contains(secret, StringComparison.Ordinal)), "Something secret is in the list.");
                await Task.Delay(1000, Cancel);
            }

            Assert.True(_bench.Running() > 1, "The bridge program does not run, so this proves little.");
            RealBench.Say($"{engine.Kind}: looked for {secrets.Count} secrets five times");
        }
    }

    [Theory]
    [InlineData(TorEngineKind.Classic)]
    [InlineData(TorEngineKind.ArtiHop)]
    public async Task Nothing_is_left_when_OnionHop_is_killed_87(TorEngineKind kind)
    {
        SkipWithoutArtiHop(kind);
        using var owner = KilledOwnerTests.Start(kind, _bench.Folders.Root, _bench.Port);
        await EngineBench.UntilAsync(() => _bench.Running() > 1, TimeSpan.FromSeconds(60));
        owner.Kill();
        await owner.WaitForExitAsync(Cancel);
        var began = Stopwatch.GetTimestamp();
        await EngineBench.UntilAsync(() => _bench.Running() == 0, TimeSpan.FromSeconds(20));
        RealBench.Say($"all gone {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s after OnionHop");
    }

    [Fact]
    public async Task ArtiHop_opens_a_page_and_changes_the_country()
    {
        SkipWithoutArtiHop(TorEngineKind.ArtiHop);
        var session = await _bench.ConnectAsync(_bench.ArtiHop, Direct.Exit("de"), TimeForDirect);
        RealBench.Say($"the page saw {await _bench.OpenPageAsync()}");
        Assert.Null(await session.ChangeExitAsync(new RelayPin.Country("nl"), Cancel));
        RealBench.Say($"the page saw {await _bench.OpenPageAsync()}");
        Assert.Null(await session.TakeNewRouteAsync(Cancel));
        await _bench.OpenPageAsync();
        await _bench.StopAsync(session);
    }

    [Fact]
    public async Task ArtiHop_opens_a_page_through_bridges()
    {
        SkipWithoutArtiHop(TorEngineKind.ArtiHop);
        var session = await _bench.ConnectAsync(_bench.ArtiHop, Direct.With([.. RealBench.Bundled(Transport.Obfs4).Take(BridgeLimits.PerAttempt)]), TimeForBridges);
        await _bench.OpenPageAsync();
        await _bench.StopAsync(session);
    }

    private void SkipWithoutArtiHop(TorEngineKind kind) =>
        Assert.SkipWhen(kind == TorEngineKind.ArtiHop && !Directory.Exists(_bench.Folders.ArtiHop), "ArtiHop is not in the folder.");

    private static async Task<string> ListProgramsAsync()
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("powershell", ["-NoProfile", "-Command", "Get-CimInstance Win32_Process | ForEach-Object CommandLine"])
            : new ProcessStartInfo("ps", ["-axww", "-o", "args"]);
        start.RedirectStandardOutput = true;
        using var list = Process.Start(start)!;
        return await list.StandardOutput.ReadToEndAsync(Cancel);
    }
}
