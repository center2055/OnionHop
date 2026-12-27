using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>The helper with admin rights, seen from the app. Null as an answer means that it worked.</summary>
public interface ITunnelHost : IAsyncDisposable
{
    /// <summary>What the helper says by itself, in order.</summary>
    event Action<HelperEvent>? Happened;

    /// <summary>
    /// The helper has ended without being told to, and the tunnel with it. The rest of what it has changed stands until
    /// <see cref="RepairAsync"/> or the start of the next helper. Never without a word: the user sees a hint and a button (3.13).
    /// </summary>
    event Action<Reason>? Lost;

    /// <summary>Asks the user and starts the helper, unless it runs already.</summary>
    Task<Reason?> AskPermissionAsync(CancellationToken cancel);

    /// <summary>While a tunnel runs: takes the new plan.</summary>
    Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel);

    Task<Reason?> StopAsync(bool keepBlock);

    Task<Reason?> ReleaseBlockAsync();

    /// <summary>Whether Tor can answer right now. Decides if the tunnel may ask it for addresses.</summary>
    Task<Reason?> TellTorReadyAsync(bool ready);

    /// <summary>Whether a helper that is gone has left something on this computer, after a crash or a power cut. Only a look.</summary>
    bool HasLeftovers();

    /// <summary>Undoes everything that any earlier session has left behind. Asks the user if no helper runs.</summary>
    Task<Reason?> RepairAsync(CancellationToken cancel);
}
