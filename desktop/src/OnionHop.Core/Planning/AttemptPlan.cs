using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Planning;

/// <summary>Everything that decides about the tries. The planner asks nobody and reads nothing else.</summary>
internal sealed record PlanInput(
    ConnectionRequest Request,
    // Where to plan for, from CountryGuess. Null: unknown.
    string? Country,
    CountryTable Countries,
    CircumventionMap Advice,
    // The public lists, all kinds together.
    ImmutableArray<BridgeLine> Known,
    BridgeTestResult Test,
    NetworkPast Past)
{
    /// <summary>What Tor's bridge service gave this user for this country. They go first, as few others have them.</summary>
    public ImmutableArray<BridgeLine> FromTor { get; init; } = [];
}

/// <summary>What a test of bridges in this network has shown. It changes the order and never takes a way out.</summary>
internal sealed record BridgeTestResult(
    // The fastest one first.
    ImmutableArray<BridgeLine> Answered,
    // Kinds of which many were asked and none answered. A kind that was not asked is not in here.
    IReadOnlySet<Transport> Silent,
    IReadOnlySet<string> DeadFronts)
{
    public static BridgeTestResult None { get; } = new([], ImmutableHashSet<Transport>.Empty, ImmutableHashSet<string>.Empty);

    /// <summary>How many said something, or did not although they were asked.</summary>
    public int Asked { get; init; }
}

/// <summary>The tries in their order. It holds no exit and no first relay, so it cannot change what the user chose there.</summary>
internal sealed record AttemptPlan(
    ImmutableArray<PlannedAttempt> Attempts,
    // Kinds that belong here but have no bridge, or like dnstt no program in this version.
    ImmutableArray<Transport> LeftOut,
    Risk Risk,
    // Whether a test of the bridges pays off before the first try. Where the direct way comes first it only costs time.
    bool TestFirst,
    // Why there is nothing to try. Null if there is.
    Reason? Problem);

internal sealed record PlannedAttempt(
    Way Way,
    AttemptOrigin Origin,
    TimeSpan Budget,
    // A limit of the user is never made longer.
    bool BudgetIsExact,
    // Empty for the direct way.
    ImmutableArray<BridgeLine> Bridges)
{
    /// <summary>The names that the bridge program will ask the network for, for the tunnel.</summary>
    public ImmutableArray<string> NamesToLookUp => [.. Bridges.SelectMany(line => line.NamesToLookUp()).Distinct(StringComparer.OrdinalIgnoreCase)];
}
