using OnionHop.App.Home;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Storage;
using OnionHop.Platform;

namespace OnionHop.App.Start;

/// <summary>The connection with the real Tor on this computer. All that the app knows about its parts stands here.</summary>
internal sealed class RealConnection : IConnection
{
    private readonly ThisComputer _computer;
    private readonly BridgeSupply _supply;
    private readonly TunnelHost _helper;
    private readonly ConnectionService _service;

    public RealConnection(bool isPreview, UserData data, TimeProvider time, Action<string> log)
    {
        _computer = new ThisComputer(AppContext.BaseDirectory, isPreview, time, log);
        _supply = new BridgeSupply(_computer.Parts, data);
        _helper = TunnelHost.OfThisComputer(time);
        _service = new ConnectionService(_computer.Parts, data, _supply, _helper);
    }

    public event Action<Snapshot>? Changed
    {
        add => _service.Changed += value;
        remove => _service.Changed -= value;
    }

    public Snapshot Current => _service.Current;

    public Task ConnectAsync(ConnectionRequest request) => _service.ConnectAsync(request);

    public Task<Reason?> ApplyAsync(ConnectionRequest request) => _service.ApplyAsync(request);

    public async Task<RouteNews> TakeNewRouteAsync() => NewsOf(await _service.NewRouteAsync());

    public Task DisconnectAsync() => _service.DisconnectAsync();

    public Task<Reason?> ReleaseTrafficAsync() => _service.ReleaseTrafficAsync();

    public async Task<bool> HasSystemProxyAsync() => await _computer.Parts.SystemProxy.ReadAsync(CancellationToken.None) is not null;

    public Task CleanUpAsync() => _service.CleanUpAsync();

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        await _helper.DisposeAsync();
        _supply.Dispose();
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
