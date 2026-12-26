using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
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
    private readonly long _began = Stopwatch.GetTimestamp();
    private ThisComputer _computer = null!;
    private WholeConnection _whole = null!;
    private string _settings = "";

    private ConnectionService Service => _whole.Service;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(RealBench.Package is not null && RealDesktop.IsDisposable, "Starts the real Tor and changes the proxy of the computer.");
        _computer = new ThisComputer(RealBench.Package!, preview: true, TimeProvider.System, _log.Enqueue);
        _whole = new WholeConnection(_computer.Parts, parts => parts);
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
        Assert.SkipWhen(kind == TorEngineKind.ArtiHop && !Directory.Exists(Path.Combine(RealBench.Package!, "artihop")), "ArtiHop is not in the folder.");
        var request = _whole.Request with { Engine = kind };
        await Service.ConnectAsync(request);
        var first = await ConnectedAsync("connected", TimeForDirect);
        await OpenPageAsync();
        var own = await _computer.Parts.SystemProxy.ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal($"127.0.0.1:{first.Ports!.Http}", own?.Http);
        Assert.True(first.SystemProxyOn);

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

        await DisconnectAsync(first.Ports);

        async Task<Snapshot> InGermanyAsync(string what)
        {
            var shot = await ConnectedAsync(what, TimeForDirect);
            if (kind == TorEngineKind.Classic) Assert.Equal("DE", shot.Route.Exit?.Country);
            return shot;
        }
    }

    [Fact]
    public async Task Through_bridges_only()
    {
        await Service.ConnectAsync(_whole.Request with { Bridges = _whole.Request.Bridges with { Policy = BridgePolicy.Always } });
        var shot = await ConnectedAsync("connected", TimeForBridges);
        RealBench.Say($"  by {((ConnectionState.Connected)shot.State).Way.Transport} at try {shot.Attempts.Length}");
        Assert.All(shot.Attempts, attempt => Assert.True(attempt.BridgesOffered > 0));
        await OpenPageAsync();

        await DisconnectAsync(shot.Ports!);
    }

    [Fact]
    public async Task Cancelled_while_Tor_starts()
    {
        await Service.ConnectAsync(_whole.Request);
        var shot = await _whole.UntilAsync(now => now.Attempts.LastOrDefault()?.Percent > 0, TimeForDirect);

        await DisconnectAsync(shot.Ports!);
        Assert.DoesNotContain(_whole.Shown, now => now.State is ConnectionState.Connected or ConnectionState.Failed);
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
    private async Task DisconnectAsync(LocalPorts ports)
    {
        var began = Stopwatch.GetTimestamp();
        await Service.DisconnectAsync();
        RealBench.Say($"  off after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s");
        Assert.Equal(Snapshot.Off with { Version = Service.Current.Version }, Service.Current);
        Assert.Equal(0, _whole.Running);
        Assert.Equal(_settings, await RealDesktop.SettingsAsync());
        await FakeTorLab.UntilFreeAsync(ports.Socks);
        await FakeTorLab.UntilFreeAsync(ports.Http!.Value);
    }
}
