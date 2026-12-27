using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Settings;

namespace OnionHop.Cli;

/// <summary>The words for people. Each says what happened and what helps.</summary>
internal static class Sentences
{
    /// <summary>Details come from the system and from Tor, so a path with the name of the user or a bridge can stand in them.</summary>
    private static readonly Redactor Redactor = new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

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

    /// <summary>With the detail, because whoever uses a command line can often do something with it.</summary>
    public static string Of(Reason reason) => Of(reason.Code) + (reason.Detail is null ? "" : $" ({Redactor.Clean(reason.Detail)})");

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
            WhyUnused.NeedsTunnel => $"{name} would need a tunnel. Here only programs that use the proxy go through Tor.",
            _ => $"{name} does not count until your country is set.",
        };
    }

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
        ReasonCode.CountryHasNoExit => "Tor has no exit in this country right now.",
        ReasonCode.PinnedExitUnavailable => "The chosen exit relay is gone. Take another one, or allow a change with --strict-exit-fingerprint off.",
        ReasonCode.PinnedFirstRelayUnavailable => "The chosen first relay is gone.",
        ReasonCode.UpstreamProxyFailed => "The proxy in front of Tor does not work.",
        ReasonCode.UpstreamProxyInsideTunnel => "The proxy in front of Tor runs on this computer, so its own traffic would go through Tor.",
        ReasonCode.ShareAddressGone => "This computer has no such network adapter or address right now.",
        ReasonCode.PortBusy => "Another program uses the port.",
        ReasonCode.ConfigRefused => "Tor refused its settings.",
        ReasonCode.EngineMissing => "Tor is missing or cannot be put into its folder.",
        ReasonCode.EngineStopped => "Tor ended by itself.",
        ReasonCode.AdminDeclined => "The rights of an administrator were refused.",
        ReasonCode.NoRightsHere => "This needs the rights of an administrator, and nobody can be asked here.",
        ReasonCode.OldVersionRunning => "OnionHop 3 is open. Close it first.",
        ReasonCode.HelperDidNotStart => "The helper of OnionHop did not start.",
        ReasonCode.HelperTooSlow => "The helper of OnionHop did not answer in time.",
        ReasonCode.NotInThisVersion => "This preview of OnionHop 4 cannot do that yet.",
        ReasonCode.TunnelStartFailed => "The tunnel did not start.",
        ReasonCode.TunnelStopped => "The tunnel ended by itself.",
        ReasonCode.TunnelNotCarrying => "The tunnel stands, but nothing goes through it.",
        ReasonCode.SystemProxyNotSet => "The proxy of the system could not be set. With --proxy-scope local it is left alone.",
        ReasonCode.NoFirewallTool => "Nothing can be blocked here, because the program for that is missing. Install the package nftables.",
        ReasonCode.BlockNotConfirmed => "It could not be confirmed that the block works.",
        ReasonCode.BlockNotReleased => "The block could not be lifted.",
        ReasonCode.TorOnlyRefused => "Windows refused the Tor-only mode.",
        ReasonCode.Canceled => "It was cancelled.",
        _ => "Something unexpected happened in OnionHop.",
    };
}
