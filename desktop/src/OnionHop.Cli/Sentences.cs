using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.Cli;

/// <summary>The words for people. Each says what happened and what helps.</summary>
internal static class Sentences
{
    /// <summary>Such as "obfs4" or "snowflake through the AMP cache".</summary>
    public static string Of(Way way)
    {
        var kind = way.Transport switch
        {
            Transport.Direct => "direct",
            Transport.Meek => "meek",
            Transport.Plain => "plain bridges",
            var other => other.TorName()!,
        };
        return kind + (way.ViaAmpCache ? " through the AMP cache" : "") + (way.Origin == BridgeOrigin.Own ? " (your own)" : "");
    }

    public static string Of(BootstrapStage stage) => stage switch
    {
        BootstrapStage.NotStarted => "Tor is starting",
        BootstrapStage.TransportStarting => "the bridge program is starting",
        BootstrapStage.ConnectingToProxy => "waiting for the proxy in front of Tor",
        BootstrapStage.Connecting => "waiting for an answer",
        BootstrapStage.Connected => "somebody has answered",
        BootstrapStage.HandshakeDone => "connected with the Tor network",
        BootstrapStage.Directory => "loading the list of the network",
        BootstrapStage.Relays => "loading the relays",
        BootstrapStage.Circuits => "building the first route",
        _ => "Tor is ready",
    };

    /// <summary>
    /// With the detail, because whoever uses a command line can often do something with it. Without internet it only names
    /// what had been seen before, in the words of the program, and that is for the log.
    /// </summary>
    public static string Of(Reason reason) =>
        Of(reason.Code) + (reason.Detail is null || reason.Code is ReasonCode.NoNetwork or ReasonCode.NothingGetsOut ? "" : $" ({reason.Detail})");

    public static string Of(UnusedSetting unused)
    {
        var name = NameOf(unused.Setting);
        return unused.Why switch
        {
            WhyUnused.BridgeIsFirstRelay => $"{name} counts only without a bridge: with one, the bridge is the first relay.",
            WhyUnused.RelayIsChosen => $"{name} does not count, because a single relay is chosen.",
            WhyUnused.WayIsChosen => $"{name} does not count, because it is already settled which bridges are used.",
            WhyUnused.NotForTheseBridges => $"{name} does not count: none of the chosen bridges can use it.",
            WhyUnused.AmpCacheHasItsFront => $"{name} count only for meek: the AMP cache works only with a front of its own.",
            WhyUnused.NoSnowflakeThroughHttpsProxy => "Snowflake is not tried, because it cannot go through an HTTPS proxy.",
            WhyUnused.ArtiHopDecides => $"{name} does not count with ArtiHop, which decides that by itself.",
            WhyUnused.ListsComeLater => unused.Setting == SettingsRegistry.Sites
                ? "Your rules for whole countries and kinds of sites do nothing yet: this preview has no lists for them."
                : $"{name} does nothing yet: this preview has no lists of the sites of a country.",
            WhyUnused.NeedsTunnel => $"{name} would need a tunnel. Here only programs that use the proxy go through Tor.",
            _ => $"{name} does not count until your country is set.",
        };
    }

    /// <summary>For the prompt. After the end the program has to be started first.</summary>
    public const string TryAgainHere = "Type disconnect to try it again.";

    /// <summary>What an end has left behind.</summary>
    public static string OfLeftovers(Snapshot now) =>
        now.HasBlock ? $"The block could not be lifted. {OfBlock(now)}"
        : now.HasOldVersionLeft ? "OnionHop 3 ended in the middle of a connection and has left its block or its DNS rule. To take them away OnionHop needs the rights of an administrator."
        : now.RepairNeeded ? "A part of the tunnel is still on this computer. To take it away OnionHop needs the rights of an administrator."
        : "The proxy of the system could not be put back, so your browser may have no connection.";

    /// <summary>What it means that a block stands while there is no connection.</summary>
    public static string OfBlock(Snapshot now) => now.BlocksOnlyApps
        ? "The chosen programs have no internet, and no program can look up websites."
        : "This computer has no internet.";

    /// <summary>The bridge programs need this way too, and Windows asks for all programs in one place. As in 3.13.</summary>
    public const string NamesInTorOnly =
        "Windows still looks up the names of websites past Tor. With `connect --mode tun` it does that through Tor too.";

    public const string TorOnlyDamaged =
        "Tor-only mode is switched on, but a part of it is missing, so programs may get out past Tor. Switch it on again with `tor-only on`, or off with `tor-only off`.";

    /// <summary>What is changed without a connection does not need the words about the tunnel.</summary>
    public static string OfCleanUp(Reason reason) => reason.Code is ReasonCode.AdminDeclined or ReasonCode.NoRightsHere
        ? "A block or a part of a tunnel is still on this computer. To take it away, start this in a terminal that runs as administrator, or say yes when the system asks."
        : Of(reason);

    /// <summary>In the words of 3.13.</summary>
    public static string OfTorOnly(Reason reason) => reason.Code is ReasonCode.AdminDeclined or ReasonCode.NoRightsHere
        ? "Changing Windows Firewall needs an Administrator terminal. Start it as Administrator and run this again."
        : Of(reason);

    private static string NameOf(Setting setting)
    {
        if (setting == SettingsRegistry.EntryCountry) return "The country of the first relay (--entry)";
        if (setting == SettingsRegistry.EntryRelay) return "Your choice of the first relay";
        if (setting == SettingsRegistry.ExitCountry) return "The exit country (--exit)";
        if (setting == SettingsRegistry.TryFirst) return "The kind of bridge to try first";
        if (setting == SettingsRegistry.AmpCache) return "The AMP cache (--snowflake-amp)";
        if (setting == SettingsRegistry.Fronts) return "Your fronts (--sni)";
        if (setting == SettingsRegistry.Sites) return "Your rules for sites";
        if (setting == SettingsRegistry.MyCountryDirect) return "The direct way to sites in your country";
        return $"The setting {setting.Key}";
    }

    private static string Of(ReasonCode code) => code switch
    {
        ReasonCode.NoNetwork => "This computer is in no network.",
        ReasonCode.NothingGetsOut => "There is a network, but nothing gets out of it. Look whether a page of the provider or the hotel wants a login.",
        ReasonCode.ClockWrong => "The clock of this computer is wrong. Tor needs the right time.",
        ReasonCode.NothingAnswered => "Nobody answered.",
        ReasonCode.NoConnectionToBridge => "No bridge or relay could be reached. This network may block them.",
        ReasonCode.HandshakeNotFinished => "Somebody answered, but the connection was cut. This network may look for Tor.",
        ReasonCode.DownloadStalled => "The connection with Tor stands still.",
        ReasonCode.NoTraffic => "Tor is ready, but nothing comes through.",
        ReasonCode.TransportDidNotStart => "The program for the bridges did not start. A virus scanner may have taken it.",
        ReasonCode.TransportBlockedLocally => "Bridges answer, but the program for them gets no connection. A firewall on this computer blocks it.",
        ReasonCode.NoBridges => "There are no bridges of this kind.",
        ReasonCode.OwnBridgesInvalid => "Your own bridges are chosen, but none of them can be used. No other ones are taken instead.",
        ReasonCode.CountryHasNoExit => "Tor has no exit in this country right now. With auto instead of a country Tor chooses one.",
        ReasonCode.PinnedExitUnavailable => "The chosen exit relay is gone. Take another one, or allow a change with --strict-exit-fingerprint off.",
        ReasonCode.PinnedFirstRelayUnavailable => "The chosen first relay is gone. With --entry auto Tor chooses one.",
        ReasonCode.UpstreamProxyFailed => "The proxy in front of Tor does not work.",
        ReasonCode.UpstreamProxyInsideTunnel => "The proxy in front of Tor runs on this computer, so its own traffic would end in the tunnel. Set the program of the proxy to go past Tor, or use --mode proxy.",
        ReasonCode.ShareAddressGone => "This computer has no such network adapter or address right now.",
        ReasonCode.PortBusy => "Another program uses the port.",
        ReasonCode.ConfigRefused => "Tor refused its settings.",
        ReasonCode.EngineMissing => "Tor is missing or cannot be put into its folder.",
        ReasonCode.EngineStopped => "Tor ended by itself.",
        ReasonCode.AdminDeclined => "The tunnel needs the rights of an administrator, and they were refused. Say yes when the system asks, or use --mode proxy, which needs no rights.",
        ReasonCode.NoRightsHere => "The tunnel needs the rights of an administrator, and nobody can be asked here. Start this with sudo, on Windows in a terminal that runs as administrator, or use --mode proxy, which needs no rights.",
        ReasonCode.OldVersionRunning => "OnionHop 3 is open. Close it first.",
        ReasonCode.HelperDidNotStart => "The helper of OnionHop did not start.",
        ReasonCode.HelperTooSlow => "The helper of OnionHop did not answer in time.",
        ReasonCode.NotInThisVersion => "This preview of OnionHop 4 cannot do that yet.",
        ReasonCode.TunnelStartFailed => "The tunnel did not start.",
        ReasonCode.TunnelStopped => "The tunnel ended by itself.",
        ReasonCode.TunnelNotCarrying => "The tunnel stands, but no page came through it. Another VPN or a security program may stand in the way.",
        ReasonCode.SystemProxyNotSet => "The proxy of the system could not be set. With --proxy-scope local it is left alone.",
        ReasonCode.NoFirewallTool => "Nothing can be blocked here, because neither nftables nor iptables works. Without the block, programs can get out past Tor. Install the package nftables, or add --block off to connect without it.",
        ReasonCode.BlockNotConfirmed => "It could not be confirmed that the block works.",
        ReasonCode.BlockNotReleased => "The block could not be lifted.",
        ReasonCode.TorOnlyRefused => "Windows refused the Tor-only mode.",
        ReasonCode.NotUndone => "The helper of OnionHop could not put everything back as it was.",
        ReasonCode.Canceled => "It was cancelled.",
        _ => "Something unexpected happened in OnionHop.",
    };
}
