using System.Collections.Immutable;
using OnionHop.Core.Bridges;

namespace OnionHop.Core.Planning;

/// <summary>Which bridges go into a try, the best first.</summary>
internal static class BridgePicker
{
    /// <summary>
    /// The bridges of one kind for one try: first those with a reason to be first, then those that answered a test, then the
    /// others mixed anew each time, so that the next connect does not begin with the same dead ones.
    /// </summary>
    public static ImmutableArray<BridgeLine> ForOneTry(
        Transport kind, ImmutableArray<BridgeLine> first, ImmutableArray<BridgeLine> others, ImmutableArray<BridgeLine> answered, Random random) =>
        [.. Ranked(kind, first, others, answered, random).DistinctBy(Address).Take(BridgeLimits.PerAttempt)];

    /// <summary>All of the user's bridges of one kind, in as many tries as that takes.</summary>
    public static ImmutableArray<ImmutableArray<BridgeLine>> ForManyTries(Transport kind, ImmutableArray<BridgeLine> own, ImmutableArray<BridgeLine> answered, Random random)
    {
        List<List<BridgeLine>> tries = [];
        foreach (var line in Ranked(kind, [], own, answered, random))
        {
            if (tries.Find(lines => lines.Count < BridgeLimits.PerAttempt && !lines.Exists(other => Address(other) == Address(line))) is { } free) free.Add(line);
            else tries.Add([line]);
        }

        return [.. tries.Select(lines => lines.ToImmutableArray())];
    }

    /// <summary>Of two bridges with the same address and port Tor uses only the last one, without a word. Snowflake lines often have the same.</summary>
    private static (string Host, int Port) Address(BridgeLine line) => (line.Host, line.Port);

    /// <summary>Nothing comes in from outside, whatever was tested.</summary>
    private static IEnumerable<BridgeLine> Ranked(
        Transport kind, ImmutableArray<BridgeLine> first, ImmutableArray<BridgeLine> others, ImmutableArray<BridgeLine> answered, Random random)
    {
        ImmutableArray<BridgeLine> best = [.. first.Where(line => line.Transport == kind)];
        var mixed = others.Where(line => line.Transport == kind).ToArray();
        random.Shuffle(mixed);
        var offered = best.Concat(mixed).ToHashSet();
        return best.Concat(answered.Where(offered.Contains)).Concat(mixed).DistinctBy(line => line.Identity);
    }
}
