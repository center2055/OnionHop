using OnionHop.App.Home;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Start;

/// <summary>What the window needs from a connection. The tests have one that connects to nothing.</summary>
internal interface IConnection : IAsyncDisposable
{
    /// <summary>Comes on any thread.</summary>
    event Action<Snapshot>? Changed;

    Snapshot Current { get; }

    Task ConnectAsync(ConnectionRequest request);

    /// <summary>
    /// Changes a connection that stands or is on its way. Null: it is taken. Otherwise the connection goes on as before.
    /// </summary>
    Task<Reason?> ApplyAsync(ConnectionRequest request);

    /// <summary>New relays for new connections. <see cref="RouteNews.None"/>: there is no connection that could have any.</summary>
    Task<RouteNews> TakeNewRouteAsync();

    Task DisconnectAsync();

    /// <summary>Lets everything out again, past Tor, and disconnects for that. Null: nothing is blocked any more.</summary>
    Task<Reason?> ReleaseTrafficAsync();

    /// <summary>Whether this desktop has a proxy setting that browsers follow.</summary>
    Task<bool> HasSystemProxyAsync();

    /// <summary>Takes away a system proxy that an OnionHop has left behind that could not end properly.</summary>
    /// <exception cref="IOException">The system does not let us.</exception>
    Task CleanUpAsync();
}
