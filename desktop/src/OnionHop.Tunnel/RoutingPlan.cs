using System.Collections.Immutable;
using System.Net;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tunnel;

/// <summary>What goes where while the tunnel stands. The helper believes nothing in it before <see cref="PlanCheck"/> has passed.</summary>
public sealed record RoutingPlan(
    // Everything without a rule: Tor for the whole computer, Direct for only some programs.
    TrafficPath Default,
    IPEndPoint TorSocks,
    // Windows refuses names that end with .onion by itself. A proxy file sends browsers with such a name to this port on
    // this computer, which takes nothing else. Null: no such port. Other systems never get one.
    int? OnionProxyPort,
    // Two of them can fit the same program. Blocked wins, then the more exact one, then Tor.
    ImmutableArray<AppRoute> Apps,
    ImmutableArray<SiteRoute> Sites,
    // Tor, the bridge programs and OnionHop itself, as full paths. They go out before every other rule, but only with TCP:
    // the tunnel program knows the sender of a packet by its port alone. If the real sender has already closed that port, it
    // can take one of these programs for the sender, and a stranger's packet would go out past Tor.
    ImmutableArray<string> EnginePaths,
    // Also their UDP from port 1024 on. Only for snowflake, which does not work without it.
    bool EngineUdp,
    // Servers that Tor itself needs, such as a proxy in front of it (#80).
    ImmutableArray<IPEndPoint> AlwaysDirect,
    NamePlan Names,
    TunnelCheck Check,
    // Counts for the block too. Closed, the network also hears no names of devices. The user's own ranges come first.
    bool AllowLocalNetwork,
    // Which of the ranges for made-up addresses is used. Another one at every start, also when the helper starts the tunnel
    // program again by itself, so that an old address never leads to another site.
    byte FakeAddressEpoch,
    TunnelOptions Options)
{
    /// <summary>Whether an address is one that this start of the tunnel program gives out, and no earlier one.</summary>
    public bool IsMadeUp(IPAddress address) =>
        IPNetwork.Parse(MadeUpAddresses.Range4(FakeAddressEpoch)).Contains(address) || IPNetwork.Parse(MadeUpAddresses.Range6(FakeAddressEpoch)).Contains(address);
}

/// <summary>
/// The site that OnionHop asks for to see whether the tunnel carries. Its rule comes before all others, because OnionHop
/// itself goes out past Tor. The token is the login at Tor's SOCKS port by which Tor's reports show that the request arrived.
/// The name is an ordinary one, because some systems refuse endings such as .onion and .invalid by themselves.
/// </summary>
public sealed record TunnelCheck(string Name, int Port, string RouteToken)
{
    // As in AppRoute.
    public override string ToString() => $"{Name}:{Port}";
}

/// <summary>Who is asked for which name. The network's own DNS server is not here: it changes with the network, and the tunnel program finds it.</summary>
public sealed record NamePlan(
    // Asked through Tor where a real address or another kind of answer is needed. Over HTTPS, so its certificate has to name
    // this address.
    IPEndPoint DnsThroughTor,
    // Endings of names at home, besides .local, .lan and .home.arpa. Only names with one part before the ending are at home:
    // the system also tries every other name with the ending behind it, and the router must not see those. Every ending in
    // here counts, so HomeEndings in the app decides what the network itself may say: with "example" in here it would hear
    // of everybody who looks for site.example.
    ImmutableArray<string> HomeSuffixes,
    // Names that the bridge programs look up, such as fronts. The network's DNS server is asked for them whoever wants to know:
    // the program behind a question can be told wrongly, and where the system asks for all programs not at all.
    ImmutableArray<string> EngineNames);
