using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>What is forgotten here would only count from the next connect on, and nobody would say so.</summary>
public sealed class RequestChangeTests
{
    private static readonly RequestChange Nothing = new(Engine: false, Exit: false, Cover: false, Tunnel: false);

    private static readonly (string Name, Func<ConnectionRequest, ConnectionRequest> Change, RequestChange Means)[] Changes =
    [
        ("the engine", old => old with { Engine = TorEngineKind.ArtiHop }, Nothing with { Engine = true }),
        ("sharing", old => old with { Share = null }, Nothing with { Engine = true }),
        ("the first relay", old => old with { Route = old.Route with { First = new RelayPin.Country("se") } }, Nothing with { Engine = true }),
        ("the exit", old => old with { Route = old.Route with { Exit = new RelayPin.Country("nl") } }, Nothing with { Exit = true }),
        ("how long relays are kept", old => Tor(old, options => options with { CircuitMinutes = 20 }), Nothing with { Engine = true }),
        ("the allowed ports", old => Tor(old, options => options with { AllowedPorts = [443] }), Nothing with { Engine = true }),
        ("the bridges", old => old with { Bridges = old.Bridges with { Policy = BridgePolicy.Always } }, Nothing with { Engine = true, Tunnel = true }),
        ("own bridges", old => old with { Bridges = old.Bridges with { Own = [] } }, Nothing with { Engine = true, Tunnel = true }),
        ("own fronts", old => old with { Bridges = old.Bridges with { Fronts = [] } }, Nothing with { Engine = true, Tunnel = true }),
        ("the proxy before Tor", old => old with { UpstreamProxy = new UpstreamProxy(UpstreamProxyKind.Https, "proxy.example", 8080, null, null) }, Nothing with { Engine = true, Tunnel = true }),
        ("the SOCKS port", old => old with { Expert = old.Expert with { SocksPort = 9999 } }, Nothing with { Engine = true, Tunnel = true }),
        ("the HTTP port", old => old with { Expert = old.Expert with { HttpPort = 9998 } }, Nothing with { Cover = true }),
        ("the mode", old => old with { Coverage = new Coverage.Browser() }, Nothing with { Cover = true, Tunnel = true }),
        ("the way of a program", old => old with { Coverage = Apps(TrafficPath.Blocked) }, Nothing with { Cover = true, Tunnel = true }),
        ("the block", old => old with { Block = true }, Nothing with { Cover = true, Tunnel = true }),
        ("the way of a site", old => old with { Sites = [] }, Nothing with { Cover = true, Tunnel = true }),
        ("the home network", old => old with { AllowHomeNetwork = !old.AllowHomeNetwork }, Nothing with { Cover = true, Tunnel = true }),
        ("the tunnel", old => old with { Expert = old.Expert with { Tunnel = old.Expert.Tunnel with { PacketSize = 1400 } } }, Nothing with { Cover = true, Tunnel = true }),
        ("an ending at home", old => old with { Expert = old.Expert with { OwnEndings = ["home.example", "corp.example"] } }, Nothing with { Cover = true, Tunnel = true }),
        ("the time for a try", old => old with { Expert = old.Expert with { TimePerTry = TimeSpan.FromMinutes(3) } }, Nothing),
        ("whether another exit will do", old => old with { Route = old.Route with { ExitMayChange = true } }, Nothing),
    ];

    public static TheoryData<string> Names => [.. Changes.Select(change => change.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_wish_reaches_the_part_that_it_is_about(string name)
    {
        var (_, change, means) = Changes.Single(change => change.Name == name);

        Assert.Equal(means, RequestChange.Between(Made(), change(Made())));
    }

    [Fact]
    public void Nothing_is_a_change_if_only_the_lists_are_other_ones() => Assert.Equal(Nothing, RequestChange.Between(Made(), Made()));

    private static ConnectionRequest Made() => ConnectionBench.Request with
    {
        Coverage = Apps(TrafficPath.Tor),
        Bridges = new BridgeChoice(BridgePolicy.Own, null, [Bridges.Sample.Line(Bridges.Sample.Obfs4(1))], ["front.example"], false, null),
        Sites = [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)],
        Share = new LanShare(IPAddress.Parse("192.168.1.20")),
        Expert = ConnectionBench.Request.Expert with { Tor = new TorOptions(null, null, 10, [80, 443]), OwnEndings = ["home.example"] },
    };

    private static Coverage.SomeApps Apps(TrafficPath path) => new([new AppRule(new AppMatcher(MatchKind.ExactPath, "/opt/browser"), path)]);

    private static ConnectionRequest Tor(ConnectionRequest old, Func<TorOptions, TorOptions> change) => old with { Expert = old.Expert with { Tor = change(old.Expert.Tor) } };
}
