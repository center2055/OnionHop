using System.Collections.Immutable;
using System.Net;
using OnionHop.Tunnel;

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
    // Null until an engine listens there. They stay the same while it starts again.
    LocalPorts? Ports,
    TunnelCarrying Tunnel,
    bool TrafficBlocked,
    TrafficCount? Traffic,
    bool SystemProxyOn,
    // Something on this computer could not be put back.
    bool CleanUpNeeded,
    ConnectionNotices Notices)
{
    /// <summary>
    /// What could not be put back is a part of a tunnel, so <see cref="ConnectionService.RepairAsync"/> has to ask for the
    /// rights of an administrator. <see cref="CleanUpNeeded"/> is set then too.
    /// </summary>
    public bool RepairNeeded { get; init; }

    /// <summary>
    /// The block that stands closes only the chosen programs. The others go on, but no program can look up a name until the
    /// tunnel is back, because Windows does it for all of them.
    /// </summary>
    public bool BlocksOnlyApps { get; init; }

    /// <summary>
    /// The lists of websites that the tunnel goes without, because they are missing or broken, by <see cref="SiteList.NameFor"/>.
    /// Their rules do nothing, so these websites go the way of the program that asks (#68).
    /// </summary>
    public ImmutableArray<string> ListsLeftOut { get; init; } = [];

    /// <summary>The Windows firewall lets only Tor out, connected or not (#94). Then nothing is led past Tor, whatever the rules say.</summary>
    public TorOnlyState TorOnly { get; init; }

    public static Snapshot Off { get; } = new(
        0, new ConnectionState.Off(), [], null, RouteInfo.Unknown, null, TunnelCarrying.NotApplicable, false, null, false, false, ConnectionNotices.None);

    /// <summary>Also one with a hole. That still closes most of the network, so it has to be taken away like a whole one.</summary>
    public bool HasBlock => TrafficBlocked || Notices.HasFlag(ConnectionNotices.BlockDamaged);

    /// <summary>What the helper has said of the block.</summary>
    internal Snapshot WithBlock(BlockState block, bool onlyApps) => this with
    {
        TrafficBlocked = block == BlockState.On,
        BlocksOnlyApps = onlyApps && block != BlockState.Off,
        Notices = block switch
        {
            BlockState.Damaged => Notices | ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged,
            BlockState.On => Notices & ~ConnectionNotices.BlockDamaged,
            _ => Notices & ~(ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged),
        },
    };
}

/// <summary>What is different from what was asked for although the connection stands. Never silent: Home has a sentence for each.</summary>
[Flags]
public enum ConnectionNotices
{
    None = 0,

    /// <summary>A server or a service: there is no system proxy that could be set, so every program has to be told the ports.</summary>
    NoDesktop = 1,

    /// <summary>Somebody else has changed the system proxy. What follows it does not go through Tor any more.</summary>
    SystemProxyTakenAway = 2,

    /// <summary>The chosen exit relay is gone. The user has allowed that another one is used meanwhile.</summary>
    OtherExit = 4,

    /// <summary>A part of the block is missing, so something may get out.</summary>
    BlockDamaged = 8,

    /// <summary>
    /// The system is set to a proxy that is not ours. Programs that follow it reach that one before the tunnel, so rules for
    /// them do nothing, and with a proxy that is gone no website opens (3.7.5).
    /// </summary>
    ForeignProxy = 16,

    /// <summary>
    /// The system refuses the tunnel an address for IPv6, so only IPv4 goes through it. On Windows mostly a tool has changed
    /// the value DisabledComponents (#81).
    /// </summary>
    NoIpv6InTunnel = 32,

    /// <summary>
    /// The tunnel was away for a moment without a block. What programs sent meanwhile went out past Tor, and what they opened
    /// then can stay there.
    /// </summary>
    WereOutside = 64,

    /// <summary>Programs that were online before the tunnel came can go on past it until they are started again (#83).</summary>
    OldConnections = 128,

    /// <summary>
    /// Somebody had taken away a part of the block. The helper has put it back, but a program can have got out until then. Stays
    /// for as long as there is a block.
    /// </summary>
    BlockWasDamaged = 256,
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
