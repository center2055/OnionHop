using System.Collections.Concurrent;
using FakeTor.Scripts;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Connecting;

/// <summary>From the click to the page and back, with the real parts and FakeTor as a program of its own.</summary>
public sealed class WholeConnectionTests : IAsyncLifetime
{
    private static readonly Uri Page = new("http://example.org/");

    private readonly string _folder = EngineBench.NewFolder();
    private readonly CallLog _calls = new();
    private readonly ConcurrentQueue<string> _log = new();
    private readonly FakeNetwork _network = new();
    private ScriptedSite _site = null!;
    private WholeConnection _whole = null!;

    private string Programs => Path.Combine(_folder, "J\u00e4ne \u6d0b\u8471 Doe");

    public ValueTask InitializeAsync()
    {
        _site = new ScriptedSite(async visitor =>
        {
            await visitor.ReadHeadAsync();
            await visitor.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 9\r\nConnection: close\r\n\r\n192.0.2.7");
        });
        var package = Path.Combine(_folder, "package");
        EngineBench.CopyFakeTor(Path.Combine(package, "tor"), "tor");
        File.WriteAllText(Path.Combine(package, "tor", "geoip"), "");
        File.WriteAllText(Path.Combine(package, "tor", "geoip6"), "");
        var computer = new ComputerParts(package, Programs, new FakeSystemProxy(_calls), _network, _ => false, () => false, TieToUs: null, TimeProvider.System, _log.Enqueue);

        CheckPage[] pages = [new(Page, TrafficCheck.OnlyAddress), new(new Uri("http://example.net/"), TrafficCheck.OnlyAddress)];
        _whole = new WholeConnection(computer, parts => parts with
        {
            PrepareFiles = async cancel =>
            {
                var place = await parts.PrepareFiles(cancel);
                await File.WriteAllTextAsync(Path.Combine(place.Folders.Data, "faketor.json"), Script.ToJson(), cancel);
                return place;
            },
            CheckTraffic = new TrafficCheck(pages, PageThroughTor.OpenAsync, TimeProvider.System).RunAsync,
            Network = parts.Network with { AnybodyAnswers = _ => Task.FromResult(true) },
        });
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _whole.DisposeAsync();
        await _site.DisposeAsync();
        await EngineBench.DeleteAsync(_folder);
    }

    private TorScript Script => ReadyScripts.GoodDirectStart.Reaches("example.org", _site.EndPoint).Reaches("example.net", _site.EndPoint);

    [Fact]
    public async Task Connect_page_new_route_other_country_killed_engine_and_disconnect()
    {
        var service = _whole.Service;
        await service.ConnectAsync(_whole.Request);
        var first = await _whole.ConnectedAsync(FakeTorLab.Patience);
        Assert.Equal("192.0.2.7", ((ConnectionState.Connected)first.State).Exit?.Address.ToString());
        Assert.Equal("192.0.2.7", await _whole.OpenAsync(Page));

        Assert.IsType<NewRouteResult.Taken>(await service.NewRouteAsync());
        await _whole.ConnectedAsync(FakeTorLab.Patience);

        var abroad = _whole.Request with { Route = new RouteChoice(null, new RelayPin.Country("us")) };
        Assert.Null(await service.ApplyAsync(abroad));
        Assert.Equal("US", (await _whole.UntilAsync(shot => shot.State is ConnectionState.Connected { Exit.Country: "US" }, FakeTorLab.Patience)).Route.Exit?.Country);
        Assert.Equal(ReasonCode.CountryHasNoExit, (await service.ApplyAsync(abroad with { Route = new RouteChoice(null, new RelayPin.Country("aq")) }))?.Code);
        await _whole.UntilAsync(shot => shot.Traffic is { Down: > 0 }, FakeTorLab.Patience);

        _whole.KillEngine();
        // This Tor is back so soon that a look now and then can miss it.
        await _whole.UntilAsync(_ => _whole.Shown.Any(shot => shot.State is ConnectionState.Reconnecting), FakeTorLab.Patience);
        var again = await _whole.ConnectedAsync(FakeTorLab.Patience);
        Assert.Equal((first.Ports!.Socks, first.Ports.Http), (again.Ports!.Socks, again.Ports.Http));
        Assert.Equal("US", ((ConnectionState.Connected)again.State).Exit?.Country);
        Assert.Equal("192.0.2.7", await _whole.OpenAsync(Page));

        await service.DisconnectAsync();
        Assert.Equal(Snapshot.Off with { Version = service.Current.Version }, service.Current);
        Assert.Equal(0, _whole.Running);
        await FakeTorLab.UntilFreeAsync(first.Ports.Socks);
        await FakeTorLab.UntilFreeAsync(first.Ports.Http!.Value);
        Assert.Equal([$"set proxy to {first.Ports.Socks}", "restore proxy", "proxy is as before"], _calls.All);
    }

    [Fact]
    public void Both_engines_are_there()
    {
        var parts = RealParts.Of(
            new ComputerParts(_folder, Programs, new FakeSystemProxy(_calls), _network, _ => false, () => false, null, TimeProvider.System, _log.Enqueue), null!, null!, _ => true, null!);

        Assert.IsType<ClassicTorEngine>(parts.CreateEngine(TorEngineKind.Classic, new Core.Runtime.EngineFolders(Programs)));
        Assert.IsType<ArtiHopEngine>(parts.CreateEngine(TorEngineKind.ArtiHop, new Core.Runtime.EngineFolders(Programs)));
    }
}
