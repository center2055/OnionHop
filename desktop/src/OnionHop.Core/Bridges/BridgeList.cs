using System.Collections.Immutable;

namespace OnionHop.Core.Bridges;

internal static class BridgeList
{
    /// <summary>The usable bridges in a text, each of them once.</summary>
    public static ImmutableArray<BridgeLine> Read(string text) =>
        [.. BridgeText.Read(text).OfType<BridgeCheck.Valid>().Select(check => check.Line).DistinctBy(line => line.Identity)];

    /// <summary>The lines whose bridge is not among the known ones.</summary>
    public static ImmutableArray<BridgeLine> Without(this IEnumerable<BridgeLine> lines, IEnumerable<BridgeLine> known)
    {
        var identities = known.Select(line => line.Identity).ToHashSet();
        return [.. lines.Where(line => !identities.Contains(line.Identity))];
    }
}
