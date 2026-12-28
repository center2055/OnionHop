using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Relays;
using OnionHop.Core.Storage;
using OnionHop.Platform;
using OnionHop.Tunnel;

namespace OnionHop.App.Start;

/// <summary>The connection with the real Tor on this computer. All that the app knows about its parts stands here.</summary>
internal sealed class RealConnection : IConnection
{
    private readonly ThisComputer _computer;
    private readonly BridgeSupply _supply;
    private readonly TunnelHost _helper;
    private readonly ConnectionService _service;

    public RealConnection(bool isPreview, UserData data, TimeProvider time, Action<string> log, LogDetail detail)
    {
        _computer = new ThisComputer(AppContext.BaseDirectory, isPreview, time, log);
        _supply = new BridgeSupply(_computer.Parts, data);
        _helper = TunnelHost.OfThisComputer(time);
        _service = new ConnectionService(_computer.Parts with { Detail = detail }, data, _supply, _helper);
    }

    public event Action<Snapshot>? Changed
    {
        add => _service.Changed += value;
        remove => _service.Changed -= value;
    }

    public Snapshot Current => _service.Current;

    public Task ConnectAsync(ConnectionRequest request) => _service.ConnectAsync(request);

    public Task<Reason?> ApplyAsync(ConnectionRequest request) => _service.ApplyAsync(request);

    public async Task<RouteNews> TakeNewRouteAsync(AppMatcher? app = null) => NewsOf(await _service.NewRouteAsync(app));

    public Task LookAgainAsync() => _service.LookAgainAsync();

    public Task<RelayList?> ReadRelaysAsync(CancellationToken cancel) => _service.ReadRelaysAsync(cancel);

    public Task DisconnectAsync() => _service.DisconnectAsync();

    public Task<Reason?> ReleaseTrafficAsync() => _service.ReleaseTrafficAsync();

    public Task<Reason?> SetTorOnlyAsync(bool isOn, CancellationToken cancel) => _service.SetTorOnlyAsync(isOn, cancel);

    public string? CountryOf(string? chosen) => _service.CountryOf(chosen);

    public async Task<TorsAnswer?> AskTorForBridgesAsync(UpstreamProxy? proxy, string? country, CancellationToken cancel) =>
        WebWay.ForBridges(Current, proxy) is { } way ? await _supply.AskTorAsync(way, country, cancel) : null;

    public async Task<LoadResult?> LoadNewListsAsync(UpstreamProxy? proxy, string? country, CancellationToken cancel) =>
        WebWay.ForBridges(Current, proxy) is { } way ? await _supply.LoadNewListsAsync(way, country, cancel) : null;

    public ImmutableArray<BridgeLine> BridgesToSearch(string? country) => _supply.ToSearch(country);

    public Task<BridgeTestReport> TestBridgesAsync(IEnumerable<BridgeLine> bridges, TestLimits limits, UpstreamProxy? proxy, Action<TestedBridge> tell, CancellationToken cancel) =>
        _supply.TestAsync(bridges, limits, proxy, tell, cancel);

    public async Task<bool> HasSystemProxyAsync() => await _computer.Parts.SystemProxy.ReadAsync(CancellationToken.None) is not null;

    public Task CleanUpAsync() => _service.CleanUpAsync();

    public Task<Reason?> RepairAsync() => _service.RepairAsync();

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        await _helper.DisposeAsync();
        await _supply.DisposeAsync();
        _computer.Dispose();
    }

    internal static RouteNews NewsOf(NewRouteResult result) => result switch
    {
        NewRouteResult.Taken => RouteNews.Taken,
        NewRouteResult.TooSoon => RouteNews.TooSoon,
        NewRouteResult.NotPossible => RouteNews.Refused,
        _ => RouteNews.None,
    };
}
