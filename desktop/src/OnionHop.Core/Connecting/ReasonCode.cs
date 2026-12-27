namespace OnionHop.Core.Connecting;

/// <summary>Every way in which a connection can fail. <see cref="ReasonTable"/> says what follows from each.</summary>
public enum ReasonCode
{
    // The network
    NoNetwork,

    /// <summary>There is a network, but no way out of it.</summary>
    NothingGetsOut,

    ClockWrong,

    // The way into Tor
    NothingAnswered,

    /// <summary>Also for the first relay of the direct way.</summary>
    NoConnectionToBridge,

    HandshakeNotFinished,
    DownloadStalled,

    /// <summary>Tor is ready, but nothing real comes through (#98).</summary>
    NoTraffic,

    TransportDidNotStart,

    /// <summary>Bridges answer, but the bridge program gets no connection: a firewall on this computer (#74).</summary>
    TransportBlockedLocally,

    NoBridges,
    OwnBridgesInvalid,

    // The choices of the user
    CountryHasNoExit,
    PinnedExitUnavailable,
    PinnedFirstRelayUnavailable,
    UpstreamProxyFailed,

    /// <summary>The proxy in front of Tor runs on this computer, and its own traffic would go through Tor (#80).</summary>
    UpstreamProxyInsideTunnel,

    ShareAddressGone,
    PortBusy,

    // The engine
    ConfigRefused,
    EngineMissing,
    EngineStopped,

    // Rights and the helper
    AdminDeclined,

    /// <summary>No desktop to ask on, and not root.</summary>
    NoRightsHere,

    /// <summary>OnionHop 3 is open.</summary>
    OldVersionRunning,

    HelperDidNotStart,
    HelperTooSlow,

    // What the connection covers

    /// <summary>It is planned and not there yet. Known before anything starts.</summary>
    NotInThisVersion,

    TunnelStartFailed,
    TunnelStopped,
    TunnelNotCarrying,
    SystemProxyNotSet,

    /// <summary>Linux without nftables and iptables: nothing can be blocked, so a connection with the block does not start.</summary>
    NoFirewallTool,

    BlockNotConfirmed,
    BlockNotReleased,
    TorOnlyRefused,

    /// <summary>The helper could not put everything back as it was.</summary>
    NotUndone,

    /// <summary>The user did not want it any more. Never shown as a failure.</summary>
    Canceled,

    Internal,
}
