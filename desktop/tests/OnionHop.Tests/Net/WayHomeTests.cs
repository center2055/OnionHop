using System.Net;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>"Only my browser" can open the page of a router or printer if the user allows the home network, and nothing else past Tor.</summary>
public sealed class WayHomeTests
{
    [Theory]
    [InlineData("http://192.168.1.1/status", "192.168.1.1:80")]
    [InlineData("http://10.0.0.7:8080/", "10.0.0.7:8080")]
    [InlineData("http://172.16.4.4/", "172.16.4.4:80")]
    public async Task A_device_at_home_is_opened_past_Tor_by_its_address(string page, string device)
    {
        await using var lab = new ProxyLab(mayGoHome: true);

        Assert.StartsWith("HTTP/1.1 200", await lab.AskAsync($"GET {page} HTTP/1.0\r\n\r\n"), StringComparison.Ordinal);

        Assert.Equal([device], lab.AtHome);
        Assert.Empty(lab.Tor.Requests);
    }

    /// <summary>A website can give a name of its own the address of the router. A browser that follows it would tell the router where it is.</summary>
    [Theory]
    [InlineData("printer.local")]
    [InlineData("router.lan")]
    [InlineData("printer")]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("[::1]")]
    [InlineData("[fd00::1]")]
    [InlineData("0.0.0.0")]
    public async Task Names_this_computer_and_all_other_ranges_stay_closed(string host)
    {
        await using var lab = new ProxyLab(mayGoHome: true);

        var answer = await lab.AskAsync($"CONNECT {host}:80 HTTP/1.1\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 403", answer, StringComparison.Ordinal);
        Assert.Contains("written as an address and not as a name", answer, StringComparison.Ordinal);
        Assert.Empty(lab.AtHome);
        Assert.Empty(lab.Tor.Requests);
    }

    [Fact]
    public async Task Without_the_permission_a_device_at_home_is_refused_and_the_page_says_why()
    {
        await using var lab = new ProxyLab();

        var answer = await lab.AskAsync("GET http://192.168.1.1/ HTTP/1.0\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 403", answer, StringComparison.Ordinal);
        Assert.Contains("your home network is allowed", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Websites_still_go_through_Tor()
    {
        await using var lab = new ProxyLab(mayGoHome: true);

        Assert.StartsWith("HTTP/1.1 200", await lab.AskAsync("GET http://example.org/ HTTP/1.0\r\n\r\n"), StringComparison.Ordinal);

        Assert.Single(lab.Tor.Requests);
        Assert.Empty(lab.AtHome);
    }

    /// <summary>Another device finds the printer by itself. This way in would lead it around the rules of the router.</summary>
    [Fact]
    public async Task Other_devices_get_no_way_home()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Elsewhere a port on the network makes the firewall ask the user.");
        var here = LanAddressFinder.ReadCards().Where(card => card.IsUp).SelectMany(card => card.Addresses).FirstOrDefault(address => !IPAddress.IsLoopback(address));
        Assert.SkipWhen(here is null, "This computer is in no network.");
        await using var lab = new ProxyLab(listenOn: here, mayGoHome: true);

        Assert.StartsWith("HTTP/1.1 403", await lab.AskAsync("GET http://192.168.1.1/ HTTP/1.0\r\n\r\n"), StringComparison.Ordinal);
        Assert.Empty(lab.AtHome);
    }
}
