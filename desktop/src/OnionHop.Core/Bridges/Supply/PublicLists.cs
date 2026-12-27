using System.Collections.Immutable;
using System.Net;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>
/// The public bridge lists of the OnionHop project, which are tested every day. Only these kinds have lists. The others have
/// fixed servers, so nobody asks for them here.
/// </summary>
internal static class PublicLists
{
    /// <summary>Fewer than this mean that the collector has a problem or that somebody has cut the answer.</summary>
    internal const int Fewest = 20;

    private const int Most = 60;

    /// <summary>The second one is there because some networks block the first one.</summary>
    private static readonly IReadOnlyList<string> Places =
    [
        "https://raw.githubusercontent.com/center2055/OnionHop-Bridges-Collector/main/bridge/",
        "https://center2055.github.io/OnionHop-Bridges-Collector/bridge/",
    ];

    /// <summary>Those that hide Tor first.</summary>
    public static IReadOnlyList<Transport> Kinds { get; } = [Transport.Obfs4, Transport.WebTunnel, Transport.Plain];

    public static string NameOf(Transport kind) => kind.TorName() ?? "vanilla";

    /// <summary>In the order in which to try them.</summary>
    public static IEnumerable<Uri> AddressesOf(Transport kind) => Places.Select(place => new Uri($"{place}{NameOf(kind)}_tested.txt"));

    /// <summary>
    /// A choice by chance, so that not everybody uses the same bridges (#44), and in which no two are in the same network or
    /// behind the same website: blocking one of those then costs only one bridge. Null if the list is not worth using.
    /// </summary>
    public static ImmutableArray<BridgeLine>? Choose(string text, Transport kind, Random random)
    {
        var bridges = BridgeList.Read(text).Where(bridge => bridge.Transport == kind).ToArray();
        random.Shuffle(bridges);
        ImmutableArray<BridgeLine> chosen = [.. bridges.DistinctBy(Neighbours, StringComparer.OrdinalIgnoreCase).Take(Most)];
        return chosen.Length < Fewest ? null : chosen;
    }

    private static string Neighbours(BridgeLine bridge)
    {
        if (WebAddress.HostOf(bridge.Args.Value("url")) is { } website) return website;
        var address = IPAddress.Parse(bridge.Host).GetAddressBytes();
        return Convert.ToHexString(address, 0, address.Length == 4 ? 2 : 4);
    }
}
