using System.Collections.Immutable;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>
/// What a connect can choose from: for every part the newer one of what came with this version and what was fetched since.
/// </summary>
internal sealed record KnownBridges
{
    private readonly ImmutableDictionary<Transport, ImmutableArray<BridgeLine>> _lists;
    private readonly SavedAnswer? _fromTor;

    /// <param name="saved">What was fetched.</param>
    /// <param name="now">Something from later was saved while the clock was wrong. Nobody knows how old that is, so it does not count.</param>
    public KnownBridges(SavedLists saved, DateTimeOffset now)
    {
        _lists = PublicLists.Kinds.ToImmutableDictionary(kind => kind, kind => saved.ListOf(kind) is { } list && Counts(list.At) && list.Read() is { Length: >= PublicLists.Fewest } bridges
            ? bridges
            : [.. BundledData.Lists.Where(bridge => bridge.Transport == kind)]);

        // Here nothing is replaced: these are few, chosen by hand, and new ones of Snowflake and meek have to arrive (3.x).
        BuiltIn = [.. BundledData.BuiltIn.Concat(saved.BuiltIn is { } more && Counts(more.At) ? more.Read() : []).DistinctBy(bridge => bridge.Identity)];
        _fromTor = saved.FromTor is { } answer && Counts(answer.List.At) ? answer : null;
        Advice = CircumventionMap.Newer(BundledData.Advice, saved.Map is { } map && Counts(map.At) ? CircumventionMap.Parse(map.Text, map.At) : null);
        All = [.. BuiltIn.Concat(PublicLists.Kinds.SelectMany(kind => _lists[kind])).DistinctBy(bridge => bridge.Identity)];

        // After an update of OnionHop its own lists can be newer than the saved ones (3.13).
        bool Counts(DateTimeOffset at) => at > BundledData.AsOf && at <= now;
    }

    /// <summary>Tor's advice for the countries.</summary>
    public CircumventionMap Advice { get; }

    /// <summary>What Tor Browser and OnionHop have built in, so everybody has them.</summary>
    public ImmutableArray<BridgeLine> BuiltIn { get; }

    /// <summary>The bridges for everybody, of all kinds.</summary>
    public ImmutableArray<BridgeLine> All { get; }

    public ImmutableArray<BridgeLine> ListOf(Transport kind) => _lists[kind];

    /// <summary>
    /// What Tor gave the user for this country, and for no other. Without those that everybody has, which are the first to be
    /// blocked and may not go in front.
    /// </summary>
    public ImmutableArray<BridgeLine> FromTor(string? country) =>
        _fromTor is not null && string.Equals(_fromTor.Country, country, StringComparison.OrdinalIgnoreCase) ? _fromTor.List.Read().Without(BuiltIn) : [];
}
