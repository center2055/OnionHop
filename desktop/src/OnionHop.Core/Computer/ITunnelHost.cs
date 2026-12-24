using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>The helper with admin rights, seen from the app. Null as an answer means that it worked.</summary>
public interface ITunnelHost : IAsyncDisposable
{
    /// <summary>What the helper says by itself, in order.</summary>
    event Action<HelperEvent>? Happened;

    /// <summary>Asks the user and starts the helper, unless it runs already.</summary>
    Task<Reason?> AskPermissionAsync(CancellationToken cancel);

    /// <summary>While a tunnel runs: takes the new plan.</summary>
    Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel);

    Task<Reason?> StopAsync(bool keepBlock);

    Task<Reason?> ReleaseBlockAsync();

    /// <summary>Whether Tor can answer right now. Decides if the tunnel may ask it for addresses.</summary>
    Task<Reason?> TellTorReadyAsync(bool ready);
}
