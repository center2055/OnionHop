using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OnionHop.Core.Net;

/// <summary>What there is to know about one network adapter to choose an address of it. Only IPv4.</summary>
public sealed record NetworkCard(
    string Name, string Description, NetworkInterfaceType Type, bool IsUp, bool HasGateway, ImmutableArray<IPAddress> Addresses);

/// <summary>One address of this computer and the adapter it belongs to.</summary>
public sealed record LanAddress(string Card, IPAddress Address);

/// <summary>Finds the addresses under which other devices at home reach this computer (#85).</summary>
public static class LanAddressFinder
{
    /// <summary>Words in the names of adapters that no other device can reach: our tunnel, those of others, and virtual machines.</summary>
    private static readonly IReadOnlyList<string> NotForOthers =
        ["onionhop", "vmware", "vmnet", "virtualbox", "vbox", "virbr", "hyper-v", "vethernet", "wsl", "docker", "podman", "lxcbr", "lxdbr", "wintun", "sing-box", "singbox", "xray"];

    /// <summary>
    /// All of them, because a router has one on each side. The one towards the internet comes first: at home it is the
    /// right one, and on a router the user has to choose (#89).
    /// </summary>
    public static ImmutableArray<LanAddress> Find(IEnumerable<NetworkCard> cards) =>
    [
        .. from card in cards
           where IsRealAndUp(card)
           orderby card.HasGateway descending
           from address in card.Addresses
           where HomeNetwork.IsPrivate(address)
           select new LanAddress(card.Name, address),
    ];

    /// <summary>
    /// Whether this computer is in any network at all. One without a gateway counts, PPPoE has none (#43). Virtual ones are
    /// always up and lead nowhere by themselves.
    /// </summary>
    public static bool HasNetwork(IEnumerable<NetworkCard> cards) => cards.Any(IsRealAndUp);

    /// <summary>
    /// The address that belongs to what the user has typed: the name of an adapter, or one of its addresses. Who names an
    /// adapter knows it, so virtual ones and other ranges count here too. Null: there is no such thing right now.
    /// </summary>
    public static LanAddress? Named(IEnumerable<NetworkCard> cards, string nameOrAddress)
    {
        var usable = cards.Where(card => card.IsUp && card.Type != NetworkInterfaceType.Loopback);
        if (IPAddress.TryParse(nameOrAddress.Trim(), out var wanted))
        {
            return usable.Where(card => card.Addresses.Contains(wanted)).Select(card => new LanAddress(card.Name, wanted)).FirstOrDefault();
        }

        return usable.Where(card => card.Name.Equals(nameOrAddress.Trim(), StringComparison.OrdinalIgnoreCase))
            .SelectMany(card => card.Addresses, (card, address) => new LanAddress(card.Name, address))
            .OrderByDescending(found => HomeNetwork.IsPrivate(found.Address))
            .FirstOrDefault();
    }

    /// <summary>Asks the system, which can take a moment. An adapter that disappears meanwhile is left out.</summary>
    public static ImmutableArray<NetworkCard> ReadCards()
    {
        var cards = ImmutableArray.CreateBuilder<NetworkCard>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                var properties = adapter.GetIPProperties();
                cards.Add(new NetworkCard(
                    adapter.Name,
                    adapter.Description,
                    adapter.NetworkInterfaceType,
                    adapter.OperationalStatus == OperationalStatus.Up,
                    properties.GatewayAddresses.Any(gateway => IsIPv4(gateway.Address) && !gateway.Address.Equals(IPAddress.Any)),
                    [.. properties.UnicastAddresses.Select(unicast => unicast.Address).Where(IsIPv4)]));
            }
            catch (NetworkInformationException)
            {
                // It is gone.
            }
        }

        return cards.ToImmutable();
    }

    private static bool IsRealAndUp(NetworkCard card) =>
        card.IsUp && card.Type is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && !IsNotForOthers(card);

    /// <summary>Docker names its other networks br- with 12 letters. A router has its own Wi-Fi in br-lan.</summary>
    private static bool IsNotForOthers(NetworkCard card) =>
        card.Name is ['b', 'r', '-', .. { Length: 12 }]
        || NotForOthers.Any(word => card.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || card.Description.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static bool IsIPv4(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork;
}
