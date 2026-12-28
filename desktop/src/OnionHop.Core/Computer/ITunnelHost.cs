using System.Collections.Immutable;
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

    /// <summary>Whether the tunnel stands. Names are asked through Tor then.</summary>
    bool IsRunning { get; }

    /// <summary>Asks the user and starts the helper, unless it runs already.</summary>
    Task<Reason?> AskPermissionAsync(CancellationToken cancel);

    /// <summary>While a tunnel runs: takes the new plan.</summary>
    Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel);

    Task<Reason?> StopAsync(bool keepBlock);

    Task<Reason?> ReleaseBlockAsync();

    /// <summary>Whether Tor can answer right now. Decides if the tunnel may ask it for addresses.</summary>
    Task<Reason?> TellTorReadyAsync(bool ready);

    /// <summary>Asks nobody and changes nothing, so it needs no rights.</summary>
    HelperTraces Look();

    /// <summary>
    /// Lets nothing out of this computer but these programs, connected or not, until it is switched off again (#94). Only on
    /// Windows. Asks the user if no helper runs.
    /// </summary>
    Task<Reason?> SetTorOnlyAsync(bool isOn, ImmutableArray<string> programs, CancellationToken cancel);

    /// <summary>Undoes everything that any earlier session has left behind. Asks the user if no helper runs.</summary>
    /// <param name="ofOldVersion">Also what <see cref="HelperTraces.HasOldVersionLeft"/> is about.</param>
    /// <param name="cancel">Ends the question for rights.</param>
    Task<Reason?> RepairAsync(bool ofOldVersion, CancellationToken cancel);
}

/// <summary>What everybody can see of the work of a helper. That of this app says the first three itself, so while it runs they are false.</summary>
/// <param name="NeedsRepair">One that is gone has left a part of its tunnel, after a crash or a power cut.</param>
/// <param name="IsBlocked">There is a block of OnionHop. It outlives its helper.</param>
/// <param name="BlocksOnlyApps">That block closes only the chosen programs, and the looking up of names for all.</param>
/// <param name="TorOnly">Belongs to no helper: it stays on until somebody switches it off.</param>
public sealed record HelperTraces(bool NeedsRepair, bool IsBlocked, bool BlocksOnlyApps, TorOnlyState TorOnly)
{
    public static HelperTraces None { get; } = new(false, false, false, TorOnlyState.Off);

    /// <summary>Another helper runs, so the block can belong to a connection that stands.</summary>
    public bool IsAtWork { get; init; }

    /// <summary>An OnionHop 3 that is gone has left its block or its rules for names, so programs get no page or find no name.</summary>
    public bool HasOldVersionLeft { get; init; }
}
