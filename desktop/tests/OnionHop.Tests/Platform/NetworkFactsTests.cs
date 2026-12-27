using System.Net;
using OnionHop.Core;
using OnionHop.Platform;

namespace OnionHop.Tests.Platform;

/// <summary>How the networks of a computer are told apart, and what counts as a change.</summary>
public sealed class NetworkFactsTests
{
    private static readonly Adapter Loopback = Adapter("lo", null, "127.0.0.1") with { IsLoopback = true };
    private static readonly Adapter Home = Adapter("eth0", "192.168.1.1", "192.168.1.20") with { SearchDomains = ["home.example", "fritz.box"] };
    private static readonly Adapter Container = Adapter("docker0", null, "172.17.0.1");

    private Adapter[] _adapters = [Loopback, Container, Home];
    private int _changes;

    /// <summary>In the same way as 3.x and the Android app, so what 3.x remembered goes on to count.</summary>
    [Fact]
    public void A_network_has_the_name_of_its_router()
    {
        using var facts = Read();

        Assert.Equal("gw:192.168.1.1", facts.Current?.Value);
    }

    /// <summary>A computer with a cable and Wi-Fi is in two networks, and each can name several endings.</summary>
    [Fact]
    public void The_endings_of_all_networks_are_known_those_of_the_first_one_first()
    {
        _adapters = [Loopback, Container with { SearchDomains = ["container"] }, Home, Adapter("wlan0", "10.0.0.1", "10.0.0.5") with { SearchDomains = ["Fritz.box", "corp"] }];
        using var facts = Read();
        Assert.Equal(["home.example", "fritz.box", "corp", "container"], facts.SearchDomains);

        // The address of the router comes first, and only then what it has to say. The tunnel has to hear of that too.
        _adapters = [Loopback, Home with { SearchDomains = ["later"] }];
        facts.Look();
        _adapters = [Loopback, Home];
        facts.Look();
        Assert.Equal(["home.example", "fritz.box"], facts.SearchDomains);
        Assert.Equal(2, _changes);
        facts.Look();
        Assert.Equal(2, _changes);
    }

    /// <summary>PPPoE has no router, and it is a network all the same (#43).</summary>
    [Fact]
    public void Without_a_router_there_is_no_name_but_a_change_is_still_seen()
    {
        _adapters = [Loopback, Adapter("ppp0", null, "203.0.113.9")];
        using var facts = Read();
        Assert.Null(facts.Current);

        _adapters = [Loopback];
        facts.Look();

        Assert.Equal((null, 1), (facts.Current, _changes));
    }

    [Fact]
    public void Another_network_is_a_change_and_is_told_once()
    {
        using var facts = Read();
        _adapters = [Loopback, Container, Home with { Router = IPAddress.Parse("10.0.0.1"), Addresses = [IPAddress.Parse("10.0.0.5")] }];
        facts.Look();
        facts.Look();

        Assert.Equal(("gw:10.0.0.1", 1), (facts.Current?.Value, _changes));
    }

    /// <summary>Two networks can have routers with the same address. The own address tells them apart, or that the cable was out for a moment.</summary>
    [Fact]
    public void Another_address_behind_the_same_router_is_a_change()
    {
        using var facts = Read();
        _adapters = [Loopback, Container, Home with { Addresses = [IPAddress.Parse("192.168.1.99")] }];
        facts.Look();

        Assert.Equal(1, _changes);
    }

    /// <summary>Otherwise every start of our own tunnel would look like another network, and the connection would begin again.</summary>
    [Fact]
    public void Our_own_tunnel_and_new_private_addresses_are_no_change()
    {
        using var facts = Read();
        _adapters =
        [
            Adapter(Contracts.TunnelAdapter.Name + "1a2b", "172.19.0.2", "172.19.0.1"), Loopback, Container,
            Home with { Addresses = [.. Home.Addresses, IPAddress.Parse("2001:db8::1234")] },
            Adapter("off", "10.9.9.9", "10.9.9.10") with { IsUp = false },
        ];
        facts.Look();

        Assert.Equal((0, "gw:192.168.1.1"), (_changes, facts.Current?.Value));
    }

    [Fact]
    public void This_computer_can_be_read() => Assert.Contains(NetworkFacts.ReadAdapters(), adapter => adapter.IsLoopback);

    private static Adapter Adapter(string name, string? router, params string[] addresses) =>
        new(name, IsUp: true, IsLoopback: false, router is null ? null : IPAddress.Parse(router), SearchDomains: [], [.. addresses.Select(IPAddress.Parse)]);

    private NetworkFacts Read()
    {
        var facts = new NetworkFacts(() => _adapters);
        facts.Changed += () => _changes++;
        return facts;
    }
}
