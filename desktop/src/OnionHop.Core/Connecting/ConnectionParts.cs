using System.Collections.Immutable;
using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Core.Engines;
using OnionHop.Core.Log;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Core.Connecting;

/// <summary>Everything a connection needs from outside. <see cref="RealParts"/> has the real ones, the tests have fakes.</summary>
internal sealed record ConnectionParts
{
    /// <summary>OnionHop 3 uses the same programs and ports, so both at once only disturb each other.</summary>
    public required Func<bool> IsOldVersionOpen { get; init; }

    public required Func<CancellationToken, Task<EnginePlace>> PrepareFiles { get; init; }

    public required Func<TorEngineKind, EngineFolders, ITorEngine> CreateEngine { get; init; }

    public required BridgeKnowledge Bridges { get; init; }

    public required NetworkParts Network { get; init; }

    /// <summary>Whether real data comes through Tor at this port, and from which address (#98).</summary>
    public required Func<int, CancellationToken, Task<CheckResult>> CheckTraffic { get; init; }

    public required ISystemProxy SystemProxy { get; init; }

    /// <summary>Whether any program on this computer listens at this port.</summary>
    public required Func<int, bool> IsListening { get; init; }

    public required TunnelParts Tunnel { get; init; }

    public required TimeProvider Time { get; init; }

    public required Random Random { get; init; }

    /// <summary>Takes any text and cleans it. Never fails, because it is also called while everything is being undone.</summary>
    public required Action<string> Log { get; init; }
}

/// <summary>What is known about bridges and countries.</summary>
internal sealed record BridgeKnowledge(
    // Read once for every round, because the lists can be renewed in the middle of one. Asks nobody.
    Func<BridgeLists> Lists,
    // Asks the bridges that the plan can use which of them answer in this network.
    Func<BridgeTestOrder, CancellationToken, Task<BridgeTestResult>> Test,
    // Gets newer lists through Tor. Runs while a connection stands, gets its SOCKS port and where the user is, and never fails.
    Func<int, string?, CancellationToken, Task> KeepFresh,
    CountryTable Countries,
    // What this computer says about where it is. Nobody is asked.
    Func<CountrySignals> Signals)
{
    /// <summary>Where the user seems to be, by two letters. Null: nobody knows.</summary>
    /// <param name="chosen">The country that the user has named, or null.</param>
    /// <param name="memory">Has the one that they named the last time.</param>
    /// <param name="now">So that an old one does not count.</param>
    public string? CountryOf(string? chosen, NetworkMemory memory, DateTimeOffset now) =>
        CountryGuess.From(Signals() with { Chosen = chosen, Remembered = memory.CountryAt(now) }, Countries)?.Code;
}

/// <summary>The bridges and the advice of one moment.</summary>
internal sealed record BridgeLists(
    // The public ones, all kinds together.
    ImmutableArray<BridgeLine> Known,
    CircumventionMap Advice,
    // What Tor's bridge service gave this user, by the country. Few others have them, so they go first.
    Func<string?, ImmutableArray<BridgeLine>> FromTor);

/// <summary>What a test of bridges has to know: the plan, what it was made from, and where the bridge program is.</summary>
internal sealed record BridgeTestOrder(AttemptPlan Plan, PlanInput Input, EngineFolders Folders);

/// <summary>The network this computer is in.</summary>
internal sealed record NetworkParts(
    INetworkFacts Facts,
    NetworkMemoryFile Memory,
    Func<IReadOnlyCollection<NetworkCard>> ReadCards,
    // Whether anybody in the internet answers, asked past Tor and through the proxy of the user if there is one.
    Func<UpstreamProxy?, CancellationToken, Task<bool>> AnybodyAnswers);

/// <summary>What leads programs into Tor that do not ask the system for a proxy.</summary>
internal sealed record TunnelParts(
    ITunnelHost Host,
    // All of OnionHop that has to reach the internet itself, for Tor-only mode.
    Func<EngineFolders, ImmutableArray<string>> Programs,
    // A new one each time, because an address that a program still has must not mean another site.
    Func<TunnelNeeds, RoutingPlan> Plan,
    // Whether a page really comes through the tunnel. The engine can say whether the request arrived.
    Func<RoutingPlan, ITorSession?, CancellationToken, Task<TunnelCarrying>> Check,
    // What the tunnel of this version cannot do. It is said before anything starts, also before the question for admin
    // rights. Null: it can be tried.
    Func<ConnectionRequest, Reason?> WhyNot)
{
    /// <summary>While it is on, the log has also what the tunnel program says about each connection.</summary>
    public LogDetail? Detail { get; init; }

    /// <summary>
    /// Loads through Tor what the rules for websites need. Runs while a connection stands, gets its SOCKS port and all these
    /// rules, and never fails. What comes counts in the next tunnel.
    /// </summary>
    public Func<int, ImmutableArray<SiteRule>, CancellationToken, Task> KeepLists { get; init; } = (_, _, _) => Task.CompletedTask;
}

/// <summary>What the plan of the tunnel is made from.</summary>
internal sealed record TunnelNeeds(
    ConnectionRequest Request,
    EngineFolders Folders,
    // The names that the bridge programs of all planned tries look up.
    ImmutableArray<string> EngineNames,
    // Snowflake does not work without UDP.
    bool WithSnowflake,
    // As the network says it.
    ImmutableArray<string> SearchDomains)
{
    /// <summary>The names with these endings are asked for in the own network and not through Tor. None if that network is closed.</summary>
    public ImmutableArray<string> EndingsAtHome => Request.AllowHomeNetwork ? HomeEndings.For(SearchDomains, Request.Expert.OwnEndings) : [];
}

/// <summary>What the check request has shown.</summary>
/// <param name="Problem">Null: real data came through.</param>
/// <param name="Exit">The address that the sites saw.</param>
internal sealed record CheckResult(Reason? Problem, IPAddress? Exit);
