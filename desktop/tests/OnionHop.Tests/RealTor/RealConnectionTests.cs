using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
using OnionHop.Platform.Proxy;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Platform;

namespace OnionHop.Tests.RealTor;

/// <summary>
/// Whole connections in the real Tor network, with the parts and the proxy setting that the app uses. They run only on
/// machines of GitHub that are thrown away afterwards, see ci/real-tor.sh, and print no address: the results are public.
/// </summary>
public sealed class RealConnectionTests : IAsyncLifetime
{
    private static readonly TimeSpan TimeForDirect = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan TimeForBridges = TimeSpan.FromMinutes(12);
    private static readonly Uri Page = new("https://check.torproject.org/api/ip");

    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<IPAddress?> _checked = new();
    private readonly long _began = Stopwatch.GetTimestamp();
    private ThisComputer _computer = null!;
    private WholeConnection _whole = null!;
    private Func<int, CancellationToken, Task<CheckResult>> _check = null!;
    private string _settings = "";

    private ConnectionService Service => _whole.Service;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null && RealDesktop.IsDisposable, "Starts the real Tor and changes the proxy of the computer.");
        _computer = new ThisComputer(RealBench.Package!, preview: true, TimeProvider.System, _log.Enqueue);
        _whole = await WholeConnection.OpenAsync(_computer.Parts, web: null, parts =>
        {
            _check = parts.CheckTraffic;
            return parts with { CheckTraffic = CheckAsync };
        });
        _settings = await RealDesktop.SettingsAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_whole is null) return;
        await _whole.DisposeAsync();
        _computer.Dispose();
        if (TestContext.Current.TestState?.Result != TestResult.Failed) return;
        foreach (var line in _log.TakeLast(60)) RealBench.Say(line);
    }

    [Theory]
    [InlineData(TorEngineKind.Classic)]
    [InlineData(TorEngineKind.ArtiHop)]
    public async Task Connect_page_new_route_other_country_killed_engine_reconnect_and_disconnect(TorEngineKind kind)
    {
        SkipWithout(kind);
        var request = _whole.Request with { Engine = kind };
        await Service.ConnectAsync(request);
        var first = await ConnectedAsync("connected", TimeForDirect);
        await OpenPageAsync();
        var own = await _computer.Parts.SystemProxy.ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal($"127.0.0.1:{first.Ports!.Http}", own?.Http);
        Assert.True(first.SystemProxyOn);

        // This is a preview. After a crash also an installed OnionHop has to find what was set before.
        Assert.True(NoteLength() > 0, "The note about the proxy is not where every OnionHop looks for it.");

        Assert.IsType<NewRouteResult.Taken>(await Service.NewRouteAsync());
        await ConnectedAsync("new route", TimeForDirect);

        Assert.Null(await Service.ApplyAsync(request with { Route = new RouteChoice(null, new RelayPin.Country("de")) }));
        await InGermanyAsync("exit in Germany");
        await OpenPageAsync();

        _whole.KillEngine();
        await _whole.UntilAsync(shot => shot.State is ConnectionState.Reconnecting, TimeForDirect);
        Assert.Equal(own, await _computer.Parts.SystemProxy.ReadAsync(TestContext.Current.CancellationToken));
        var again = await InGermanyAsync("connected again");
        Assert.Equal((first.Ports.Socks, first.Ports.Http), (again.Ports!.Socks, again.Ports.Http));
        await OpenPageAsync();
        await _whole.UntilAsync(shot => shot.Traffic is { Down: > 0 } || kind == TorEngineKind.ArtiHop, TimeForDirect);

        await DisconnectAsync();

        async Task<Snapshot> InGermanyAsync(string what)
        {
            var shot = await ConnectedAsync(what, TimeForDirect);
            if (kind == TorEngineKind.Classic) Assert.Equal("DE", shot.Route.Exit?.Country);
            return shot;
        }
    }

    /// <summary>People compare: if a website tells another country than Home, they take it for a leak.</summary>
    [Fact]
    public async Task Home_shows_the_exit_that_a_browser_gets()
    {
        var expert = _whole.Request.Expert;
        await Service.ConnectAsync(_whole.Request with { Expert = expert with { Tor = expert.Tor with { CircuitMinutes = 1 } } });
        await ConnectedAsync("connected", TimeForDirect);
        await SameExitAsync("after the connect");
        var alike = 0;
        for (var login = 0; login < 5; login++)
        {
            if (Equals(await AddressAsync(Socks(new NetworkCredential("check", $"{login}"))), ShownExit)) alike++;
        }
        RealBench.Say($"  with a login of its own {alike} of 5 pages come out there");

        Assert.IsType<NewRouteResult.Taken>(await Service.NewRouteAsync());
        await ConnectedAsync("new route", TimeForDirect);
        await SameExitAsync("after a new route");

        for (var minute = 1; minute <= 3; minute++)
        {
            await Task.Delay(TimeSpan.FromSeconds(65), TestContext.Current.CancellationToken);
            await SameExitAsync("after Tor took other relays by itself");
        }

        await DisconnectAsync();
    }

    /// <summary>Also says how often a check comes out where a browser does. Only if it always did could Home show the address.</summary>
    [Fact]
    public async Task With_ArtiHop_Home_names_no_exit()
    {
        SkipWithout(TorEngineKind.ArtiHop);
        await Service.ConnectAsync(_whole.Request with { Engine = TorEngineKind.ArtiHop });
        await ConnectedAsync("connected", TimeForDirect);
        var seen = new List<IPAddress>();
        for (var page = 0; page < 20; page++)
        {
            if (await AddressAsync(Socks(null)) is { } address) seen.Add(address);
        }

        RealBench.Say($"  {seen.Count} of 20 pages came, from {seen.Distinct().Count()} exits, {seen.Zip(seen.Skip(1)).Count(pair => !pair.First.Equals(pair.Second))} changes");
        Assert.NotEmpty(seen);
        RealBench.Say($"  the check of the connect: {(_checked.FirstOrDefault() is { } first ? seen.Count(first.Equals) : 0)} of these pages came out there");
        for (var look = 1; look <= 6; look++)
        {
            var found = (await CheckAsync(Service.Current.Ports!.Socks, TestContext.Current.CancellationToken)).Exit;
            var page = await AddressAsync(Socks(null));
            RealBench.Say($"  look {look}: {(found is null || page is null ? "no address" : found.Equals(page) ? "as the browser" : "another one than the browser")}");
            await Task.Delay(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.Null(ShownExit);

        await DisconnectAsync();
    }

    [Fact]
    public async Task Through_bridges_only()
    {
        await Service.ConnectAsync(_whole.Request with { Bridges = _whole.Request.Bridges with { Policy = BridgePolicy.Always } });
        var shot = await ConnectedAsync("connected", TimeForBridges);
        RealBench.Say($"  by {((ConnectionState.Connected)shot.State).Way.Transport} at try {shot.Attempts.Length}");
        Assert.All(shot.Attempts, attempt => Assert.True(attempt.BridgesOffered > 0));
        await OpenPageAsync();

        await DisconnectAsync();
    }

    [Fact]
    public async Task Cancelled_while_Tor_starts()
    {
        await Service.ConnectAsync(_whole.Request);
        await _whole.UntilAsync(now => now.Attempts.LastOrDefault()?.Percent > 0, TimeForDirect);

        await DisconnectAsync();
        Assert.DoesNotContain(_whole.Shown, now => now.State is ConnectionState.Connected or ConnectionState.Failed);
    }

    private async Task<CheckResult> CheckAsync(int socksPort, CancellationToken cancel)
    {
        var result = await _check(socksPort, cancel);
        _checked.Enqueue(result.Exit);
        return result;
    }

    private IPAddress? ShownExit => (Service.Current.State as ConnectionState.Connected)?.Exit?.Address;

    private static void SkipWithout(TorEngineKind kind) =>
        Assert.SkipWhen(kind == TorEngineKind.ArtiHop && !Directory.Exists(Path.Combine(RealBench.Package!, "artihop")), "ArtiHop is not in the folder.");

    /// <summary>Opens pages as a browser does, by the HTTP proxy and by the SOCKS port, until both come out where Home says.</summary>
    private async Task SameExitAsync(string when)
    {
        var began = Stopwatch.GetTimestamp();
        for (var rounds = 1; ; rounds++)
        {
            var byHttp = await AddressAsync(new WebProxy($"http://127.0.0.1:{Service.Current.Ports!.Http}"));
            var bySocks = await AddressAsync(Socks(null));
            var took = Stopwatch.GetElapsedTime(began);
            if (byHttp is not null && byHttp.Equals(ShownExit) && byHttp.Equals(bySocks))
            {
                RealBench.Say($"  {when} Home and the browser say the same in round {rounds}, after {took.TotalSeconds:0.0} s");
                return;
            }

            RealBench.Say($"  {when}: HTTP {Compared(byHttp)}, SOCKS {Compared(bySocks)}");
            Assert.True(took < TimeSpan.FromSeconds(60), "Home shows another exit than the browser gets.");
            await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        }

        string Compared(IPAddress? seen) => seen is null ? "no page" : Equals(seen, ShownExit) ? "as shown" : ShownExit is null ? "not shown yet" : "another one";
    }

    private WebProxy Socks(NetworkCredential? login) => new($"socks5://127.0.0.1:{Service.Current.Ports!.Socks}") { Credentials = login };

    /// <summary>What a website sees. Null: this one does not answer.</summary>
    private static async Task<IPAddress?> AddressAsync(WebProxy proxy)
    {
        using var client = new HttpClient(new SocketsHttpHandler { Proxy = proxy }) { Timeout = TimeSpan.FromSeconds(30) };
        try
        {
            using var answer = JsonDocument.Parse(await client.GetStringAsync(Page, TestContext.Current.CancellationToken));
            return IPAddress.Parse(answer.RootElement.GetProperty("IP").GetString()!);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<Snapshot> ConnectedAsync(string what, TimeSpan limit)
    {
        var shot = await _whole.ConnectedAsync(limit);
        var hops = shot.Route.Knowledge == RouteKnowledge.Known ? $"by {shot.Route.First?.Country} {shot.Route.Middle?.Country} {shot.Route.Exit?.Country}" : "the engine does not tell the route";
        RealBench.Say($"{Stopwatch.GetElapsedTime(_began).TotalSeconds,4:0} s  {what}, {hops}");
        return shot;
    }

    /// <summary>Some exits are broken. A user would ask again too.</summary>
    private async Task OpenPageAsync()
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                using var answer = JsonDocument.Parse(await _whole.OpenAsync(Page));
                Assert.True(answer.RootElement.GetProperty("IsTor").GetBoolean());
                return;
            }
            catch (HttpRequestException error) when (tries < 5)
            {
                RealBench.Say($"  page: {error.HttpRequestError}");
                await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>Nothing may be left, however the connection went.</summary>
    private async Task DisconnectAsync()
    {
        var began = Stopwatch.GetTimestamp();
        await Service.DisconnectAsync();
        RealBench.Say($"  off after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
        Assert.Equal(Snapshot.Off with { Version = Service.Current.Version }, Service.Current);
        Assert.Equal(0, _whole.Running);
        Assert.Equal(_settings, await RealDesktop.SettingsAsync());
        Assert.Equal(0, NoteLength());
        await FakeTorLab.UntilFreeAsync(_whole.Request.Expert.SocksPort);
        await FakeTorLab.UntilFreeAsync(_whole.Request.Expert.HttpPort);
    }

    private static long NoteLength() =>
        new FileInfo(Path.Combine(ProgramsFolder.Of(preview: false), SystemProxy.NoteFile)) is { Exists: true } note ? note.Length : 0;
}
