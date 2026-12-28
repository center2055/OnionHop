using OnionHop.Core.Bridges;

namespace OnionHop.Core.Connecting;

/// <summary>What the percentage of the engine means to a person. In the order in which the stages are reached.</summary>
public enum BootstrapStage
{
    NotStarted,

    /// <summary>The bridge program has to answer Tor.</summary>
    TransportStarting,

    /// <summary>The proxy in front of Tor has to answer.</summary>
    ConnectingToProxy,

    /// <summary>A bridge or the first relay has to answer.</summary>
    Connecting,

    /// <summary>The first relay or a bridge has answered.</summary>
    Connected,

    HandshakeDone,

    /// <summary>The list of the network is loaded.</summary>
    Directory,

    Relays,
    Circuits,
    Done,
}

public static class BootstrapStages
{
    /// <summary>Tor has the certificate of the other side.</summary>
    private const int Handshake = 14;

    /// <summary>
    /// The programs for Snowflake and meek tell Tor of a connection before they have one, even without any network. So with
    /// them somebody has only answered when the handshake is on its way.
    /// </summary>
    public static BootstrapStage Of(int percent, Transport kind) =>
        kind is Transport.Snowflake or Transport.Meek && percent < Handshake && Of(percent) == BootstrapStage.Connected ? BootstrapStage.Connecting : Of(percent);

    /// <summary>
    /// The numbers are Tor's own (control-spec, bootstrap phases). At 2 percent the bridge program runs and looks for a
    /// bridge: Tor stays there if all bridges are dead or blocked, so this is not the fault of the program.
    /// </summary>
    public static BootstrapStage Of(int percent) => percent switch
    {
        >= 100 => BootstrapStage.Done,
        >= 75 => BootstrapStage.Circuits,
        >= 45 => BootstrapStage.Relays,
        >= 25 => BootstrapStage.Directory,
        >= 15 => BootstrapStage.HandshakeDone,
        >= 10 => BootstrapStage.Connected,
        2 or >= 4 => BootstrapStage.Connecting,
        3 => BootstrapStage.ConnectingToProxy,
        1 => BootstrapStage.TransportStarting,
        _ => BootstrapStage.NotStarted,
    };

    /// <summary>The reason of a try that came this far and no further: a time limit names the step where it stopped (#89).</summary>
    public static ReasonCode WhenStuck(this BootstrapStage stage) => stage switch
    {
        BootstrapStage.NotStarted => ReasonCode.NothingAnswered,
        BootstrapStage.TransportStarting => ReasonCode.TransportDidNotStart,
        BootstrapStage.ConnectingToProxy => ReasonCode.UpstreamProxyFailed,
        BootstrapStage.Connecting => ReasonCode.NoConnectionToBridge,
        BootstrapStage.Connected => ReasonCode.HandshakeNotFinished,
        BootstrapStage.Done => ReasonCode.NoTraffic,
        _ => ReasonCode.DownloadStalled,
    };
}
