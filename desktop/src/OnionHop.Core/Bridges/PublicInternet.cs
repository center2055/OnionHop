using System.Collections.Immutable;
using System.Net;

namespace OnionHop.Core.Bridges;

/// <summary>
/// Which addresses a bridge test may contact. A hostile bridge list must not be able to scan the network at home, so this
/// is asked for every address, also for what a name turned out to be.
/// </summary>
internal static class PublicInternet
{
    /// <summary>
    /// While the tunnel runs, names can turn out to be one of these. They lead nowhere from here. The same ranges as in
    /// MadeUpAddresses of the tunnel, a test compares them.
    /// </summary>
    internal static readonly ImmutableArray<IPNetwork> MadeUpByTunnel = [IPNetwork.Parse("198.18.0.0/15"), IPNetwork.Parse("fd6f:6e69:6f6e::/48")];

    /// <summary>
    /// In a network with IPv6 only, the last four bytes behind this are an address of IPv4, and the router goes there. The
    /// range 64:ff9b:1::/48 is the same for networks of one owner.
    /// </summary>
    private static readonly IPNetwork Translated = IPNetwork.Parse("64:ff9b::/96");

    private static readonly ImmutableArray<IPNetwork> Reserved =
    [
        .. MadeUpByTunnel,
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
            "192.168.0.0/16", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
            "::/96", "64:ff9b:1::/48", "2001:db8::/32", "fc00::/7", "fe80::/10", "fec0::/10", "ff00::/8",
        }.Select(network => IPNetwork.Parse(network)),
    ];

    public static bool Holds(IPAddress address)
    {
        var real = address.IsIPv4MappedToIPv6 || Translated.Contains(address) ? new IPAddress(address.GetAddressBytes().AsSpan(12)) : address;
        return !Reserved.Any(network => network.Contains(real));
    }

    public static bool IsMadeUp(IPAddress address) => MadeUpByTunnel.Any(network => network.Contains(address));
}
