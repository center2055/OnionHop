using System.Net;
using System.Net.NetworkInformation;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>Where the ports are open and for whom, for each way to share Tor (#85, #89).</summary>
public sealed class SharedAccessTests
{
    private static readonly IReadOnlyList<NetworkCard> Cards =
    [
        LanAddressFinderTests.Card("eth0", NetworkInterfaceType.Ethernet, "10.24.7.15"),
        LanAddressFinderTests.Card("wlan0", NetworkInterfaceType.Wireless80211, "192.168.4.1"),
        LanAddressFinderTests.Card("wan", NetworkInterfaceType.Ethernet, "203.0.113.9"),
    ];

    [Fact]
    public void Not_shared_means_only_this_computer()
    {
        var access = SharedAccess.For(null, Cards);

        Assert.Equal([IPAddress.Loopback], access.ListenOn);
        Assert.Empty(access.Shown);
    }

    [Fact]
    public void Shared_everywhere_shows_every_address_at_home()
    {
        var access = SharedAccess.For(new LanShare(null), Cards);

        Assert.Equal([IPAddress.Any], access.ListenOn);
        Assert.Equal(["10.24.7.15", "192.168.4.1"], access.Shown.Select(address => address.ToString()));
    }

    /// <summary>This computer still needs its own port, for its browser and for the HTTP proxy.</summary>
    [Fact]
    public void Shared_on_one_address_is_open_there_and_here()
    {
        var access = SharedAccess.For(new LanShare(IPAddress.Parse("192.168.4.1")), Cards);

        Assert.Equal(["127.0.0.1", "192.168.4.1"], access.ListenOn.Select(address => address.ToString()));
        Assert.Equal("192.168.4.1", Assert.Single(access.Shown).ToString());
    }

    /// <summary>#89: it went on with another address, and the devices on the other side of the router could use it.</summary>
    [Fact]
    public void An_address_that_is_gone_stops_the_connect()
    {
        var error = Assert.Throws<ReasonException>(() => SharedAccess.For(new LanShare(IPAddress.Parse("192.168.4.2")), Cards));

        Assert.Equal(ReasonCode.ShareAddressGone, error.Reason.Code);
    }

    [Theory]
    [InlineData(null, "127.0.0.1", true)]
    [InlineData(null, "192.168.4.30", true)]
    [InlineData(null, "169.254.3.3", true)]
    [InlineData(null, "198.51.100.7", false)]
    [InlineData("192.168.4.1", "192.168.4.30", true)]
    [InlineData("192.168.4.1", "198.51.100.7", false)]
    [InlineData("203.0.113.9", "198.51.100.7", true)]
    public void Only_devices_at_home_may_connect_unless_the_user_picks_an_address_outside(string? onlyOn, string device, bool may)
    {
        var access = SharedAccess.For(new LanShare(onlyOn is null ? null : IPAddress.Parse(onlyOn)), Cards);

        Assert.Equal(may, access.MayConnect(IPAddress.Parse(device)));
    }
}
