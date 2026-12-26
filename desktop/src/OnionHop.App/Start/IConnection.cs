using OnionHop.Core.Connecting;

namespace OnionHop.App.Start;

/// <summary>What the window needs from a connection. The tests have one that connects to nothing.</summary>
internal interface IConnection : IAsyncDisposable
{
    /// <summary>Comes on any thread.</summary>
    event Action<Snapshot>? Changed;

    Snapshot Current { get; }

    Task ConnectAsync(ConnectionRequest request);

    Task DisconnectAsync();

    /// <summary>Takes away a system proxy that an OnionHop has left behind that could not end properly.</summary>
    /// <exception cref="IOException">The system does not let us.</exception>
    Task CleanUpAsync();
}
