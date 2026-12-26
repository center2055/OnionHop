using FakeTor.Scripts;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Engines;

/// <summary>What all tests with a running FakeTor need. There are three classes of them so that they run at the same time.</summary>
public abstract class SessionTests : IAsyncLifetime
{
    private readonly LocalServer _server = new();

    internal EngineBench Bench { get; private set; } = new();

    internal FastClock Clock { get; } = new();

    protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected static TorScript Good => ReadyScripts.GoodDirectStart;

    /// <summary>With one site that can be reached, example.org.</summary>
    protected TorScript Site => WithSite(Good);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await Bench.DisposeAsync();
        await _server.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected TorScript WithSite(TorScript script) => script.Reaches("example.org", _server.EndPoint);

    /// <summary>From now on the time limits of the engine pass only when the test says so.</summary>
    protected async Task UseClockAsync()
    {
        await Bench.DisposeAsync();
        Bench = new EngineBench(Clock);
    }

    /// <summary>The route after one more check with this password.</summary>
    protected async Task<RouteInfo> RouteOfCheckAsync(ITorSession session, string password)
    {
        var before = await session.ReadRouteAsync(Cancel);
        Assert.Equal(0, await Bench.AskAsync("example.org", password: password));
        var route = before;
        for (var i = 0; route == before && i < 200; i++)
        {
            await Task.Delay(10, Cancel);
            route = await session.ReadRouteAsync(Cancel);
        }

        return route;
    }
}
