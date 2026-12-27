using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Net;
using OnionHop.Tests.Connecting;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Net;

namespace OnionHop.Tests.Covering;

/// <summary>The ports of a connection: which ones, for whom, and that they stay.</summary>
public sealed class EntrancesTests : IAsyncDisposable
{
    private readonly ConcurrentQueue<string> _log = new();
    private readonly Entrances _entrances;

    public EntrancesTests() => _entrances = new Entrances(() => [LanAddressFinderTests.Card("eth0", NetworkInterfaceType.Ethernet, "192.168.4.1")], TimeProvider.System, _log.Enqueue);

    public ValueTask DisposeAsync() => _entrances.DisposeAsync();

    [Fact]
    public async Task The_ports_are_those_that_the_user_has_chosen()
    {
        var port = FakeTorLab.FreePort();
        var ports = await _entrances.OpenAsync(With(9050, port));

        Assert.Equal((9050, port), (ports.Socks, ports.Http));
        Assert.Empty(ports.Shared);
        using var app = await Visitor.CallAsync(new IPEndPoint(IPAddress.Loopback, port));
    }

    [Fact]
    public async Task If_the_HTTP_port_is_in_use_the_next_free_one_is_taken() // (#28)
    {
        var (other, port) = Listener();
        using (other)
        {
            var ports = await _entrances.OpenAsync(With(9050, port));

            Assert.InRange(ports.Http!.Value, port + 1, port + 30);
            Assert.Equal(9050, ports.Socks);
            Assert.Contains(_log, line => line.Contains($"{port}", StringComparison.Ordinal));
        }
    }

    /// <summary>Tor itself takes that one in a moment.</summary>
    [Fact]
    public async Task The_HTTP_proxy_never_takes_the_port_of_Tor()
    {
        var port = FakeTorLab.FreePort();

        Assert.InRange((await _entrances.OpenAsync(With(port, port))).Http!.Value, port + 1, port + 30);
    }

    [Fact]
    public async Task Without_any_free_port_SOCKS_still_works() // (#28)
    {
        // If somebody else has it at this moment, that is as good.
        using var other = FakeTorLab.IsFree(IPEndPoint.MaxPort) ? Taken(IPEndPoint.MaxPort) : null;

        var ports = await _entrances.OpenAsync(With(9050, IPEndPoint.MaxPort));

        Assert.Equal((9050, null), (ports.Socks, ports.Http));
    }

    [Fact]
    public async Task The_same_wish_keeps_the_open_port_and_another_one_does_not()
    {
        var first = await _entrances.OpenAsync(With(9050, 0));
        using var app = await Visitor.CallAsync(new IPEndPoint(IPAddress.Loopback, first.Http!.Value));

        Assert.Same(first, await _entrances.OpenAsync(With(9050, 0) with { Route = new RouteChoice(null, new RelayPin.Country("nl")) }));
        Assert.NotSame(first, await _entrances.OpenAsync(With(9051, 0)));
    }

    /// <summary>What people have typed into other programs goes on working, and nothing of the old one stays open.</summary>
    [Fact]
    public async Task Another_wish_gets_the_same_HTTP_port()
    {
        var port = FakeTorLab.FreePort();
        await _entrances.OpenAsync(With(9050, port));

        Assert.Equal(port, (await _entrances.OpenAsync(With(9051, port))).Http);
    }

    [Fact]
    public async Task The_ports_are_free_again_at_the_end()
    {
        var port = (await _entrances.OpenAsync(With(9050, 0))).Http!.Value;

        await _entrances.DisposeAsync();

        Assert.Null(_entrances.Ports);
        await FakeTorLab.UntilFreeAsync(port);
    }

    [Fact]
    public async Task An_address_for_sharing_that_is_gone_stops_the_connect() // (#89)
    {
        var error = await Assert.ThrowsAsync<ReasonException>(() => _entrances.OpenAsync(With(9050, 0) with { Share = new LanShare(IPAddress.Parse("192.168.4.2")) }));

        Assert.Equal(ReasonCode.ShareAddressGone, error.Reason.Code);
    }

    /// <summary>The page shows what people type into their other devices (#85, #89).</summary>
    [Fact]
    public async Task What_other_devices_have_to_know_is_shown()
    {
        // The address of this test does not exist here, so the HTTP proxy cannot open it. Tor opens its port itself.
        var ports = await _entrances.OpenAsync(With(9050, FakeTorLab.FreePort()) with { Share = new LanShare(IPAddress.Parse("192.168.4.1")) });

        Assert.Equal(new IPEndPoint(IPAddress.Parse("192.168.4.1"), 9050), Assert.Single(ports.Shared));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task There_is_no_way_home_in_other_modes_or_without_the_permission(bool onlyBrowser, bool isAllowed)
    {
        var request = (onlyBrowser ? ConnectionBench.Request : ConnectionBench.OnlyPorts) with { AllowHomeNetwork = isAllowed };

        Assert.StartsWith("HTTP/1.1 403", await AskAsync(request, "192.168.1.1"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_my_browser_reaches_the_home_network()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Elsewhere it takes seconds until a closed port is known to be closed.");
        var here = LanAddressFinder.ReadCards().SelectMany(card => card.Addresses).FirstOrDefault(HomeNetwork.IsPrivate);
        Assert.SkipWhen(here is null, "This computer is in no private network.");

        Assert.StartsWith("HTTP/1.1 502", await AskAsync(ConnectionBench.Request, $"{here}:{FakeTorLab.FreePort()}"), StringComparison.Ordinal);
    }

    private async Task<string> AskAsync(ConnectionRequest request, string device)
    {
        var ports = await _entrances.OpenAsync(request);
        using var app = await Visitor.CallAsync(new IPEndPoint(IPAddress.Loopback, ports.Http!.Value));
        await app.SendAsync($"GET http://{device}/ HTTP/1.0\r\n\r\n");
        return await app.ReadToEndAsync();
    }

    private static ConnectionRequest With(int socksPort, int httpPort) =>
        ConnectionBench.Request with { Expert = ConnectionBench.Request.Expert with { SocksPort = socksPort, HttpPort = httpPort } };

    private static (TcpListener Listener, int Port) Listener()
    {
        var port = FakeTorLab.FreePort();
        return (Taken(port), port);
    }

    private static TcpListener Taken(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        listener.Start();
        return listener;
    }
}
