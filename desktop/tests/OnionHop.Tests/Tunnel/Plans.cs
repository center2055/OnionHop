using System.Net;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Tunnel;

/// <summary>A plan with one of everything, which the check accepts.</summary>
internal static class Plans
{
    public static RoutingPlan Full { get; } = new(
        TrafficPath.Tor,
        IPEndPoint.Parse("127.0.0.1:9050"),
        OnionProxyPort: 9081,
        [
            new(new(MatchKind.ExactPath, @"C:\Program Files\Mail\mail.exe"), TrafficPath.Tor, "a1B2"),
            new(new(MatchKind.AppFolder, "/opt/chat"), TrafficPath.Direct, null),
            new(new(MatchKind.MacBundle, "/Applications/Some Browser.app"), TrafficPath.Tor, null),
            new(new(MatchKind.StorePackage, "Some.Video-App_0123456789abc"), TrafficPath.Tor, "e6F7"),
            new(new(MatchKind.Snap, "some-browser_two"), TrafficPath.Blocked, null),
            new(new(MatchKind.Name, "Epic Games Launcher.exe"), TrafficPath.Blocked, null),
        ],
        [
            new(SiteKind.Domain, "xn--bcher-kva.example", TrafficPath.Direct, []),
            new(SiteKind.AddressRange, "192.0.2.0/24", TrafficPath.Direct, []),
            new(SiteKind.Country, "xx", TrafficPath.Direct, [new("geoip-xx", new byte[] { 1, 2, 3 })]),
            new(SiteKind.Category, "category-ads-all", TrafficPath.Blocked, [new("geosite-category-ads-all", new byte[] { 0, 255 })]),
        ],
        [@"C:\Users\Jane Doe\AppData\Local\OnionHop\tor\tor.exe"],
        EngineUdp: true,
        [IPEndPoint.Parse("[2001:db8::7]:1080")],
        new(IPEndPoint.Parse("192.0.2.53:443"), ["corp.example"], ["front.example"]),
        new("check.example", 443, "c4D5"),
        AllowLocalNetwork: true,
        FakeAddressEpoch: 3,
        new(StackKind.Gvisor, PacketSize: 1400, Ipv6: false));
}
