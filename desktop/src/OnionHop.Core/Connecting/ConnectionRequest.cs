using System.Collections.Immutable;
using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Tunnel;

namespace OnionHop.Core.Connecting;

/// <summary>Everything the user has chosen for one connection. The program never changes any of it by itself.</summary>
public sealed record ConnectionRequest(
    Coverage Coverage,
    BridgeChoice Bridges,
    RouteChoice Route,
    TorEngineKind Engine,
    // Nothing leaves this computer past Tor, also while there is no connection. Only the helper of the tunnel can do that, so
    // it counts only with a tunnel.
    bool Block,
    LanShare? Share,
    UpstreamProxy? UpstreamProxy,
    ImmutableArray<SiteRule> Sites,
    ExpertOptions Expert,
    // Whether programs may reach devices at home without Tor, such as a printer.
    bool AllowHomeNetwork = true)
{
    /// <summary>The same with a tunnel that leads nothing past Tor.</summary>
    public ConnectionRequest WithoutDirect() => this with
    {
        Coverage = Coverage switch
        {
            Coverage.SomeApps some => new Coverage.WholeComputer(NotDirect(some.Apps)),
            Coverage.WholeComputer whole => new Coverage.WholeComputer(NotDirect(whole.Apps)),
            _ => Coverage,
        },
        Sites = Sites.RemoveAll(rule => rule.Path == TrafficPath.Direct),
    };

    private static ImmutableArray<AppRule> NotDirect(ImmutableArray<AppRule> apps) => apps.RemoveAll(rule => rule.Path == TrafficPath.Direct);
}

/// <summary>What goes through Tor.</summary>
public abstract record Coverage
{
    private Coverage() { }

    /// <summary>Only what the user points at the ports. Touches nothing on the computer.</summary>
    public sealed record PortOnly : Coverage;

    /// <summary>What uses the system's proxy. Never needs admin rights (#84).</summary>
    public sealed record Browser(bool SocksOnly = false) : Coverage;

    public sealed record SomeApps(ImmutableArray<AppRule> Apps) : Coverage;

    public sealed record WholeComputer(ImmutableArray<AppRule> Apps) : Coverage;
}

/// <summary>The way of one program. How it is recognised is also its name for everything else, such as a new route of its own.</summary>
public sealed record AppRule(AppMatcher App, TrafficPath Path);

/// <summary>The way of a site, a range, a country or a category. Counts only in the tunnel.</summary>
public sealed record SiteRule(SiteKind Kind, string Value, TrafficPath Path);

public sealed record BridgeChoice(
    BridgePolicy Policy,
    // Only for FirstKind and OnlyKind.
    Transport? Kind,
    ImmutableArray<BridgeLine> Own,
    // Front names of the user for snowflake and meek.
    ImmutableArray<string> Fronts,
    bool ViaAmpCache,
    // Where the user is, if they said so. Null: guess.
    string? Country);

public enum BridgePolicy
{
    Automatic,

    /// <summary>Any kind, but never a direct try.</summary>
    Always,

    Never,

    /// <summary>This kind first, then as Automatic.</summary>
    FirstKind,

    OnlyKind,

    /// <summary>The user's own bridges and nothing else, ever (#70).</summary>
    Own,
}

/// <summary>Null is any relay. The exit may only change if the user allowed that for the time when their relay is gone.</summary>
public sealed record RouteChoice(RelayPin? First, RelayPin? Exit, bool ExitMayChange = false);

public abstract record RelayPin
{
    private RelayPin() { }

    public sealed record Country(string Code) : RelayPin;

    public sealed record Relay(string Fingerprint) : RelayPin;
}

public enum TorEngineKind
{
    Classic,
    ArtiHop,
}

/// <summary>Lets other devices at home use Tor. Null: on all addresses of this computer.</summary>
public sealed record LanShare(IPAddress? OnlyOn);

/// <summary>A proxy that Tor itself has to go through.</summary>
public sealed record UpstreamProxy(UpstreamProxyKind Kind, string Host, int Port, string? User, string? Password)
{
    public override string ToString() => $"{Kind} proxy";
}

public enum UpstreamProxyKind
{
    Socks5,
    Https,
}

/// <summary>What only 'All settings' shows.</summary>
public sealed record ExpertOptions(
    int SocksPort,
    int HttpPort,
    // Set by the user it is exact. Null: OnionHop decides for each way.
    TimeSpan? TimePerTry,
    TorOptions Tor,
    TunnelOptions Tunnel)
{
    /// <summary>Endings of names in the own network that the user typed, for the tunnel.</summary>
    public ImmutableArray<string> OwnEndings { get; init; } = [];
}

/// <summary>Where a value is null, Tor decides.</summary>
public sealed record TorOptions(
    bool? Ipv6,
    bool? Padding,
    int CircuitMinutes,
    // The only ports this network lets out. Empty: all.
    ImmutableArray<int> AllowedPorts);
