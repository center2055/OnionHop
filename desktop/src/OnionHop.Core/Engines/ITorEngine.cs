using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;

namespace OnionHop.Core.Engines;

/// <summary>A program that speaks Tor.</summary>
public interface ITorEngine
{
    TorEngineKind Kind { get; }

    EngineCapabilities Can { get; }

    /// <summary>
    /// Starts the program and comes back as soon as it can be asked, long before it is connected. Whoever cancels gets no
    /// session, and nothing of it is left running.
    /// </summary>
    /// <exception cref="ReasonException">It did not start.</exception>
    Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel);
}

/// <summary>What an engine can do. The page greys out the rest and says why.</summary>
[Flags]
public enum EngineCapabilities
{
    None = 0,
    Bridges = 1,
    UpstreamProxy = 2,
    ExitCountry = 4,
    PinnedRelays = 8,
    Route = 16,
    NewRoute = 32,
    AppRoutes = 64,
    OnionServices = 128,
}

/// <summary>One start. The ports are fixed from outside, because they have to stay the same when the engine starts again.</summary>
public sealed record EngineStart(
    int SocksPort,
    ImmutableArray<BridgeLine> Bridges,
    RouteChoice Route,
    UpstreamProxy? UpstreamProxy,
    LanShare? Share,
    TorOptions Options);

/// <summary>One running engine. To dispose it is to end the program; that takes a limited time and is done only when it is gone.</summary>
public interface ITorSession : IAsyncDisposable
{
    /// <summary>All reports from the start on, for one reader. Ends when the engine ends.</summary>
    IAsyncEnumerable<BootstrapProgress> Progress { get; }

    /// <summary>Done when the engine is gone, with the reason that its last words give. Never fails.</summary>
    Task<Reason> Exited { get; }

    /// <summary>
    /// Takes another exit while connected, for new connections. Null: it does. This and the next four changes never fail
    /// otherwise: any reason means that the engine goes on as before, and has to start again to do what is wanted.
    /// </summary>
    Task<Reason?> ChangeExitAsync(RelayPin? wanted, CancellationToken cancel);

    /// <summary>Takes other bridges. Only an engine that was started with bridges can.</summary>
    Task<Reason?> ChangeBridgesAsync(ImmutableArray<BridgeLine> bridges, CancellationToken cancel);

    /// <summary>New connections go over other relays. Open ones stay as they are.</summary>
    Task<Reason?> TakeNewRouteAsync(CancellationToken cancel);

    /// <summary>
    /// The same for one program, by its password at the SOCKS port. Its open connections break, those of all others go on.
    /// </summary>
    Task<Reason?> TakeNewRouteOfAsync(string login, CancellationToken cancel);

    /// <summary>
    /// Off as soon as the tunnel is gone, on when it is back. An engine that is left on loses all its connections, blames its
    /// relays, and can need minutes. Off closes the open connections of all programs.
    /// </summary>
    Task<Reason?> SetNetworkAsync(bool enabled, CancellationToken cancel);

    /// <summary>
    /// The relays that a page gets which is opened now without a login, as a browser and the check of OnionHop do. Tor takes
    /// others every few minutes by itself, so this can be asked all the time.
    /// </summary>
    Task<RouteInfo> ReadRouteAsync(CancellationToken cancel);

    /// <summary>
    /// How often a program has asked for a site since the start, by its password at the SOCKS port. So the tunnel can tell a
    /// request that never arrived from a site that does not answer. Null: the engine does not tell.
    /// </summary>
    int? CountRequestsOf(string login);

    /// <summary>Null: the engine does not count, or is gone.</summary>
    Task<TrafficCount?> ReadTrafficAsync(CancellationToken cancel);

    /// <summary>The relays that a user can choose, from the list that the engine works with. Null: it tells none, or is gone.</summary>
    Task<RelayList?> ReadRelaysAsync(CancellationToken cancel);
}

/// <summary>
/// How far the engine is, counted as Tor does. An engine that counts in another way translates, because a try that gets
/// stuck takes its reason from this number (#89). The problem is what the engine complains about right now, such as a wrong
/// clock. It only counts if the try ends there, because Tor complains about single bridges all the time (#44).
/// </summary>
public sealed record BootstrapProgress(int Percent, Reason? Problem = null);
