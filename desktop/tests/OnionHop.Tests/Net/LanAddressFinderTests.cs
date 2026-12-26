using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>Which addresses other devices can use, on the computers of the people who had the wrong ones (#85, #89).</summary>
public sealed class LanAddressFinderTests
{
    [Fact]
    public void A_computer_at_home_has_one_address() => Assert.Equal(
        ["Ethernet 192.168.1.20"],
        Find(Card("Loopback", NetworkInterfaceType.Loopback, "127.0.0.1"), Card("Ethernet", "192.168.1.20", hasGateway: true)));

    /// <summary>#85: the address of a virtual machine stood there, and no phone could reach it.</summary>
    [Theory]
    [InlineData("vEthernet (Default Switch)", "")]
    [InlineData("Ethernet 3", "VMware Virtual Ethernet Adapter for VMnet8")]
    [InlineData("Ethernet 4", "VirtualBox Host-Only Ethernet Adapter")]
    [InlineData("vmnet8", "")]
    [InlineData("docker0", "")]
    [InlineData("br-0123456789ab", "")]
    [InlineData("OnionHop1a2b", "sing-tun Tunnel")]
    [InlineData("tun9", "Wintun Userspace Tunnel")]
    public void Virtual_adapters_are_left_out(string name, string description) => Assert.Equal(
        ["Wi-Fi 10.0.0.5"],
        Find(Card(name, "172.20.0.1") with { Description = description }, Card("Wi-Fi", "10.0.0.5", hasGateway: true)));

    [Fact]
    public void Adapters_that_are_off_or_tunnels_are_left_out() => Assert.Empty(
        Find(Card("Ethernet", "192.168.1.20") with { IsUp = false }, Card("tun0", NetworkInterfaceType.Tunnel, "10.8.0.2")));

    /// <summary>169.254 means that nobody has given out an address, and the others are in the internet.</summary>
    [Fact]
    public void Only_addresses_of_home_networks_count() => Assert.Equal(
        ["Ethernet 172.31.0.1"],
        Find(Card("Ethernet", "169.254.7.7", "203.0.113.9", "100.64.0.9", "172.32.0.1", "172.31.0.1")));

    /// <summary>#89: a small router with one side to the internet and one to its own Wi-Fi.</summary>
    [Fact]
    public void A_router_shows_both_sides_and_first_the_one_to_the_internet() => Assert.Equal(
        ["eth0 10.24.7.15", "br-lan 192.168.4.1"],
        Find(Card("br-lan", "192.168.4.1"), Card("docker0", "172.17.0.1"), Card("eth0", "10.24.7.15", hasGateway: true)));

    [Theory]
    [InlineData("wlan0", "192.168.4.1")]
    [InlineData(" WLAN0 ", "192.168.4.1")]
    [InlineData("docker0", "172.17.0.1")]
    [InlineData("eth0", "10.24.7.15")]
    [InlineData("10.24.7.15", "10.24.7.15")]
    [InlineData("203.0.113.9", "203.0.113.9")]
    [InlineData("127.0.0.1", null)]
    [InlineData("lo", null)]
    [InlineData("off0", null)]
    [InlineData("192.168.4.2", null)]
    [InlineData("wlan1", null)]
    [InlineData("::1", null)]
    [InlineData("", null)]
    public void Who_names_an_adapter_or_an_address_gets_that_or_nothing(string name, string? address)
    {
        NetworkCard[] cards =
        [
            Card("lo", NetworkInterfaceType.Loopback, "127.0.0.1"),
            Card("eth0", "203.0.113.9", "10.24.7.15"),
            Card("wlan0", "192.168.4.1"),
            Card("docker0", "172.17.0.1"),
            Card("off0", "192.168.9.1") with { IsUp = false },
        ];

        Assert.Equal(address, LanAddressFinder.Named(cards, name)?.Address.ToString());
    }

    [Fact]
    public void This_computer_can_be_read() =>
        Assert.Contains(LanAddressFinder.ReadCards(), card => card.Type == NetworkInterfaceType.Loopback && card.Addresses.Contains(IPAddress.Loopback));

    internal static NetworkCard Card(string name, NetworkInterfaceType type, params string[] addresses) =>
        new(name, "", type, IsUp: true, HasGateway: false, [.. addresses.Select(IPAddress.Parse)]);

    private static NetworkCard Card(string name, string address, bool hasGateway) => Card(name, address) with { HasGateway = hasGateway };

    private static NetworkCard Card(string name, params string[] addresses) => Card(name, NetworkInterfaceType.Ethernet, addresses);

    private static IEnumerable<string> Find(params ImmutableArray<NetworkCard> cards) =>
        LanAddressFinder.Find(cards).Select(found => $"{found.Card} {found.Address}");
}
