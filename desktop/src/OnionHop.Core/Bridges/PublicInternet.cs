using System.Collections.Immutable;
using System.Net;

namespace OnionHop.Core.Bridges;

/// <summary>
/// Which addresses a bridge test may contact. A hostile bridge list must not be able to scan the network at home, so this
/// is asked for every address, also for what a name turned out to be.
/// </summary>
internal static class PublicInternet
{
    private static readonly ImmutableArray<IPNetwork> Reserved =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.2.0/24",
            "192.168.0.0/16", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
            "::/127", "2001:db8::/32", "fc00::/7", "fe80::/10", "fec0::/10", "ff00::/8",
        }.Select(network => IPNetwork.Parse(network)),
    ];

    public static bool Holds(IPAddress address)
    {
        var real = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return !Reserved.Any(network => network.Contains(real));
    }
}
