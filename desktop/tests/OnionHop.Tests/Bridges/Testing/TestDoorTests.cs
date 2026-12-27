using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Tests.Net;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Bridges.Testing;

/// <summary>The door as it is in the program, with the real rule about addresses.</summary>
public sealed class TestDoorTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_real_door_does_not_go_to_this_computer_or_to_the_network_at_home()
    {
        await using var server = new LocalService(LocalService.SilentAsync);
        var door = TestDoor.ToInternet(null);
        foreach (var host in new[] { "127.0.0.1", "192.168.1.1", "::1", "192.0.2.1", "198.18.0.1" })
        {
            await Assert.ThrowsAsync<NotAskedException>(() => door.OpenAsync(new Destination(host, server.EndPoint.Port), Cancel));
            Assert.False(door.MayContact(host));
        }

        // A name that everybody has, and that leads home.
        await Assert.ThrowsAsync<IOException>(() => door.OpenAsync(new Destination("localhost", server.EndPoint.Port), Cancel));
        Assert.Equal(0, server.Visits);
        Assert.True(door.MayContact("8.8.8.8"));
    }

    /// <summary>A website in a line can have any name. One that no system and no proxy can take must not end the whole test.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_name_that_is_too_long_leads_nowhere(bool isBehindProxy)
    {
        await using var socks = new FakeSocks(_ => null, method: 0);
        var door = TestDoor.ToInternet(isBehindProxy ? new UpstreamProxy(UpstreamProxyKind.Socks5, "127.0.0.1", socks.Port, null, null) : null);
        var name = string.Join('.', Enumerable.Repeat("part", 60));
        await Assert.ThrowsAsync<IOException>(() => door.OpenAsync(new Destination(name, 443), Cancel));
        Assert.Empty(socks.Questions);
    }

    /// <summary>The tunnel is another program part that does not know this one, so both have the ranges.</summary>
    [Fact]
    public void The_made_up_addresses_are_those_of_the_tunnel() =>
        Assert.Equal(MadeUpAddresses.AllRanges, PublicInternet.MadeUpByTunnel.Select(range => range.ToString()));
}
