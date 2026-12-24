using System.Collections.Immutable;
using System.Net;

namespace OnionHop.Core.Connecting;

/// <summary>Everything there is to know about the connection at one moment. The version only ever goes up.</summary>
public sealed record Snapshot(
    long Version,
    ConnectionState State,
    // All tries of this connect. The running one is the last and also stands in the state.
    ImmutableArray<Attempt> Attempts,
    // What was asked for. What really stands is told by the fields below. Null while off.
    Coverage? Coverage,
    RouteInfo Route,
    // Null while no engine listens there.
    LocalPorts? Ports,
    TunnelCarrying Tunnel,
    bool TrafficBlocked,
    TrafficCount? Traffic,
    bool SystemProxyOn,
    // Something on this computer could not be put back.
    bool CleanUpNeeded)
{
    public static Snapshot Off { get; } = new(
        0, new ConnectionState.Off(), [], null, RouteInfo.Unknown, null, TunnelCarrying.NotApplicable, false, null, false, false);
}

/// <summary>Bytes since the engine started, as it counts them. Whoever shows a speed works it out.</summary>
public sealed record TrafficCount(long Down, long Up);

/// <summary>Where other programs reach Tor. Shared are the addresses for other devices.</summary>
public sealed record LocalPorts(int Socks, int? Http, ImmutableArray<IPEndPoint> Shared);

public enum TunnelCarrying
{
    /// <summary>There is no tunnel.</summary>
    NotApplicable,

    Yes,
    No,

    /// <summary>Never shown as if all were well (#83).</summary>
    NotSure,
}
