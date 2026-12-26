namespace OnionHop.Tunnel.SingBox;

/// <summary>Names of devices at home. Only the network's own DNS server knows them.</summary>
internal static class HomeNames
{
    // At most one ordinary part before the ending, and any number of service parts such as _ipp._tcp.
    private const string OnePart = @"^(_[^.]+\.)*([^_.][^.]*\.)?(_[^.]+\.)*";

    private static IReadOnlyList<string> UsualEndings { get; } = ["local", "lan", "home.arpa"];

    /// <summary>
    /// Endings with a single part that exist on no public server (RFC 6762, appendix G). Any other one is left out: a strange
    /// network that calls itself "com" would else hear of every site that ends with it.
    /// </summary>
    private static IReadOnlyList<string> PrivateEndings { get; } = ["home", "corp", "internal", "intranet", "private", "localdomain"];

    /// <summary>The questions "which name has this address" for the private ranges.</summary>
    public static IReadOnlyList<string> Reverse { get; } =
    [
        ".10.in-addr.arpa", ".168.192.in-addr.arpa", ".254.169.in-addr.arpa",
        .. Enumerable.Range(16, 16).Select(number => $".{number}.172.in-addr.arpa"),
        ".c.f.ip6.arpa", ".d.f.ip6.arpa", ".8.e.f.ip6.arpa",
    ];

    /// <summary>Also a name without any dot, such as "printer".</summary>
    public static IReadOnlyList<string> Patterns(IEnumerable<string> searchDomains) =>
        ["^[^.]+$", .. Endings(searchDomains).Select(ending => $"{OnePart}{AppPattern.Escaped(ending)}$")];

    public static IReadOnlyList<string> Below(IEnumerable<string> searchDomains) => [.. Endings(searchDomains).Select(ending => "." + ending)];

    private static IEnumerable<string> Endings(IEnumerable<string> searchDomains) =>
        UsualEndings.Concat(searchDomains.Where(ending => ending.Contains('.', StringComparison.Ordinal) || PrivateEndings.Contains(ending))).Distinct();
}
