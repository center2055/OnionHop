using System.Diagnostics;
using System.Text.RegularExpressions;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.Engines;
using OnionHop.Tunnel;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// The real Tor network, on a machine of GitHub: see ci/real-tor.sh. Everywhere else these are skipped, because they start
/// programs that people may not want to be seen with, and take minutes.
/// </summary>
public sealed partial class RealTorTests : IAsyncLifetime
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

        using (var one = await _bench.OpenAsync("token one"))
        using (var other = await _bench.OpenAsync("token two"))
        {
            Assert.Null(await session.TakeNewRouteOfAsync("token one", Cancel));
            Assert.Empty(await one.ReadToEndAsync());
            var goesOn = other.ReadToEndAsync();
            await Task.Delay(1000, Cancel);
            Assert.False(goesOn.IsCompleted);
            Assert.Null(await session.TakeNewRouteAsync(Cancel));
            await PauseAsync(session);
            Assert.Empty(await goesOn);
        }

        await _bench.OpenPageAsync();
        var traffic = await session.ReadTrafficAsync(Cancel);
        Assert.True(traffic?.Down > 10_000 && traffic.Up > 1_000, $"{traffic}");
        await _bench.StopAsync(session);
    }

    /// <summary>So the check of the tunnel knows whether its question has reached Tor, when no page comes back.</summary>
    [Fact]
    public async Task What_the_tunnel_asks_for_is_counted_by_the_login()
    {
        var session = await _bench.ConnectAsync(_bench.Classic, Direct, TimeForDirect);
        using var app = await _bench.OpenAsync("mine", TunnelLogins.User);
        using var other = await _bench.OpenAsync("mine", "another user");

        // Its answer comes after all that Tor has told before.
        await session.ReadTrafficAsync(Cancel);

        // One more for each exit that did not work.
        Assert.InRange(session.CountRequestsOf("mine") ?? 0, 1, 10);
        Assert.Equal(0, session.CountRequestsOf("somebody"));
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

        if (kind == Transport.Obfs4)
        {
            await PauseAsync(session);
            await _bench.OpenPageAsync();
            Assert.Null(await session.ChangeBridgesAsync([.. RealBench.Bundled(Transport.WebTunnel).Take(BridgeLimits.PerAttempt)], Cancel));
            await _bench.OpenPageAsync();
            RealBench.Say("a page also after a new start of the tunnel and with other bridges");
        }

        await _bench.StopAsync(session);
    }

    /// <summary>With two circuits for one connection about one request in ten came out in the old country, so 30 would show it.</summary>
    [Fact]
    public async Task After_a_change_no_request_leaves_in_the_old_country()
    {
        var session = await _bench.ConnectAsync(_bench.Classic, Direct.Exit("nl"), TimeForDirect);
        await _bench.OpenPageAsync();
        Assert.Equal("NL", (await session.ReadRouteAsync(Cancel)).Exit?.Country);
        await _bench.StopAsync(session);

        // From here on Tor starts with any exit, so there are pairs of circuits when the first change comes.
        session = await _bench.ConnectAsync(_bench.Classic, Direct, TimeForDirect);
        for (var i = 0; i < 3; i++) await _bench.OpenPageAsync(withOwnRelays: true);
        var (asSeen, before) = (0, "");
        foreach (var country in new[] { "DE", "NL", "US", "DE", "NL", "US" })
        {
            Assert.Null(await session.ChangeExitAsync(new RelayPin.Country(country), Cancel));
            for (var i = 0; i < 5; i++)
            {
                // First as a browser, then as programs that have relays of their own.
                var seen = await _bench.OpenPageAsync(withOwnRelays: i > 0);
                if (i == 0) Assert.Equal(country, (await session.ReadRouteAsync(Cancel)).Exit?.Country);
                Assert.NotEqual(before, seen);
                if (seen == country) asSeen++;
            }

            before = country;
        }

        RealBench.Say($"For {asSeen} of 30 requests the page saw an address of the wanted country");

        Assert.Null(await session.ChangeExitAsync(null, Cancel));
        await _bench.OpenPageAsync();
        await _bench.StopAsync(session);
    }

    /// <summary>
    /// Without bridges Tor itself logs in. With them it hands the login on to lyrebird, the only bridge program that can do
    /// this (#88), and there every sign that is special in an address has to be escaped.
    /// </summary>
    [Fact]
    public async Task Through_a_proxy_with_a_password_and_then_through_bridges_88()
    {
        await using var proxy = new ProxyWithPassword();
        var session = await _bench.ConnectAsync(_bench.Classic, Behind(proxy), TimeForDirect);
        await _bench.OpenPageAsync();
        var alone = proxy.LetThrough;
        Assert.True(alone > 0);
        await _bench.StopAsync(session);

        var bridges = RealBench.Bundled(Transport.Obfs4).Take(BridgeLimits.PerAttempt);
        session = await _bench.ConnectAsync(_bench.Classic, Behind(proxy).With([.. bridges]), TimeForBridges);
        await _bench.OpenPageAsync();
        Assert.True(proxy.LetThrough > alone);
        RealBench.Say($"{proxy.LetThrough} connections went through the proxy");
        await _bench.StopAsync(session);

        // This proxy takes no UDP, so Snowflake cannot work. That is said at once and not after minutes at 0 percent.
        session = await _bench.StartAsync(_bench.Classic, Behind(proxy).With([.. RealBench.Bundled(Transport.Snowflake)]));
        var reason = await session.Exited.WaitAsync(TimeSpan.FromSeconds(30), Cancel);
        RealBench.Say($"Snowflake behind it: {reason}");
        Assert.Equal(ReasonCode.UpstreamProxyFailed, reason.Code);
    }

    /// <summary>Every user of a computer can read the arguments of all programs (#81).</summary>
    [Theory]
    [InlineData(TorEngineKind.Classic, "--defaults-torrc")]
    [InlineData(TorEngineKind.ArtiHop, "--bridges-config")]
    public async Task The_list_of_all_programs_holds_no_bridge_and_no_password_81(TorEngineKind kind, string argument)
    {
        SkipWithoutArtiHop(kind);
        await using var proxy = new ProxyWithPassword();
        var bridges = RealBench.Bundled(Transport.Obfs4).Take(BridgeLimits.PerAttempt).ToArray();
        var secrets = bridges.SelectMany(bridge => bridge.Args.Select(arg => arg.Value).Append(bridge.Host).Append(bridge.Fingerprint!))
            .Where(word => word.Length > 6).Append(ProxyWithPassword.Password).Append(Uri.EscapeDataString(ProxyWithPassword.Password)).ToList();
        if (kind == TorEngineKind.Classic) await _bench.StartAsync(_bench.Classic, Behind(proxy).With([.. bridges]));
        else await _bench.StartAsync(_bench.ArtiHop, Direct.With([.. bridges]));

        var most = 0;
        for (var i = 0; i < 5; i++)
        {
            var programs = await ListProgramsAsync();
            Assert.Contains(argument, programs, StringComparison.Ordinal);
            Assert.True(!secrets.Exists(secret => programs.Contains(secret, StringComparison.Ordinal)), "A bridge or the password of the proxy is in the list.");
            Assert.False(HashOfPassword().IsMatch(programs), "The hash of Tor's password is in the list.");
            most = Math.Max(most, _bench.Running());
            await Task.Delay(1000, Cancel);
        }

        Assert.True(most > 1, "The bridge program never ran, so this proves little.");
        RealBench.Say($"looked for {secrets.Count} secrets five times");
    }

    [Theory]
    [InlineData(TorEngineKind.Classic)]
    [InlineData(TorEngineKind.ArtiHop)]
    public async Task Nothing_is_left_when_OnionHop_is_killed_87(TorEngineKind kind)
    {
        SkipWithoutArtiHop(kind);
        using var owner = KilledOwner.Start(kind, _bench.Folders.Root, _bench.Port);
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

    /// <summary>
    /// With some of the public bridges Arti says 100 percent, and then finds none among them that it can use for a page (two
    /// of the first six tries). One good try is enough here too.
    /// </summary>
    [Fact]
    public async Task ArtiHop_opens_a_page_through_bridges()
    {
        SkipWithoutArtiHop(TorEngineKind.ArtiHop);
        for (var tries = 1; ; tries++)
        {
            var bridges = RealBench.Bundled(Transport.Obfs4).Skip((tries - 1) * BridgeLimits.PerAttempt).Take(BridgeLimits.PerAttempt);
            var session = await _bench.ConnectAsync(_bench.ArtiHop, Direct.With([.. bridges]), TimeForBridges);
            try
            {
                await _bench.OpenPageAsync();
                await _bench.StopAsync(session);
                return;
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException && tries < 4)
            {
                RealBench.Say("no page with these bridges");
                await session.DisposeAsync();
            }
        }
    }

    /// <summary>As when the tunnel is gone for a moment.</summary>
    private static async Task PauseAsync(ITorSession session)
    {
        Assert.Null(await session.SetNetworkAsync(enabled: false, Cancel));
        await Task.Delay(500, Cancel);
        Assert.Null(await session.SetNetworkAsync(enabled: true, Cancel));
    }

    [GeneratedRegex("16:[0-9A-F]{58}")]
    private static partial Regex HashOfPassword();

    private EngineStart Behind(ProxyWithPassword proxy) =>
        Direct with { UpstreamProxy = new(UpstreamProxyKind.Socks5, "127.0.0.1", proxy.Port, ProxyWithPassword.User, ProxyWithPassword.Password) };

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
