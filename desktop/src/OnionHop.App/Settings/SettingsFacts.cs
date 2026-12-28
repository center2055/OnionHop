using System.Collections.Immutable;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Relays;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>What the page has to know besides the settings.</summary>
/// <param name="System">Some settings count only on one of them.</param>
/// <param name="Usual">What this version hears of while nobody has chosen.</param>
internal sealed record SettingsFacts(SystemKind System, UpdateChannel Usual)
{
    public ConnectionFacts Connection { get; init; } = new(IsOn: false, TakenPort: null, Ports: null);

    public bool HasSystemProxy { get; init; } = true;

    public int OwnBridges { get; init; }

    /// <summary>The last list of the network.</summary>
    public RelayList Relays { get; init; } = RelayList.None;

    /// <summary>The network adapters. Null: nobody has looked yet.</summary>
    public ImmutableArray<NetworkCard>? Cards { get; init; }

    /// <summary>There is a login for the proxy, but this user or this computer cannot open it.</summary>
    public bool HasLostLogin { get; init; }
}

/// <summary>The part of the state of the connection that this page depends on. Everything else changes every second.</summary>
/// <param name="IsOn">There is a connection, or a try.</param>
/// <param name="TakenPort">The last try has failed because another program has this port.</param>
/// <param name="Ports">Where Tor can be reached now.</param>
internal sealed record ConnectionFacts(bool IsOn, int? TakenPort, LocalPorts? Ports)
{
    /// <summary>The block stands, so nothing leaves past Tor.</summary>
    public bool IsBlocked { get; init; }

    public static ConnectionFacts Of(Snapshot now, int socksPort) => new(
        now.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting),

        // Only Tor needs its port, and it has the one of the settings. The HTTP port takes another one by itself (#28).
        now.State is ConnectionState.Failed { Report.Main.Code: ReasonCode.PortBusy } ? socksPort : null,
        now.Ports) { IsBlocked = now.TrafficBlocked };
}
