using System.Net;

namespace OnionHop.Core.Net;

/// <summary>Tells addresses that exist only here or at home from those of the internet.</summary>
internal static class HomeNetwork
{
    private static readonly IReadOnlyList<IPNetwork> Private = [IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"), IPNetwork.Parse("192.168.0.0/16")];

    /// <summary>What a device gives itself when nobody hands out addresses, and the private ranges of IPv6.</summary>
    private static readonly IReadOnlyList<IPNetwork> Local = [IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("fe80::/10"), IPNetwork.Parse("fc00::/7")];

    /// <summary>Not at home, but no exit of Tor can reach them either.</summary>
    private static readonly IReadOnlyList<IPNetwork> Unreachable = [IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("100.64.0.0/10"), IPNetwork.Parse("::/128")];

    /// <summary>The ranges that a router at home hands out.</summary>
    public static bool IsPrivate(IPAddress address) => IsIn(Private, address);

    /// <summary>This computer or a device in the same home.</summary>
    public static bool IsAtHome(IPAddress address) => IPAddress.IsLoopback(address) || IsIn(Private, address) || IsIn(Local, address);

    public static bool IsBeyondTor(IPAddress address) => IsAtHome(address) || IsIn(Unreachable, address);

    private static bool IsIn(IReadOnlyList<IPNetwork> networks, IPAddress address)
    {
        // The same address can be written as IPv6, and must not slip through that way.
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return networks.Any(network => network.Contains(plain));
    }
}
