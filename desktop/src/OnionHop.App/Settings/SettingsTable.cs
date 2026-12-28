using System.Collections.Immutable;
using OnionHop.Core.Settings;
using All = OnionHop.Core.Settings.SettingsRegistry;

namespace OnionHop.App.Settings;

/// <summary>Where every setting stands and how it is called. People know the parts and most of the names from OnionHop 3.</summary>
internal static class SettingsTable
{
    /// <summary>In the order of the page.</summary>
    public static ImmutableArray<SettingsRow> Rows { get; } =
    [
        new(RowId.ConnectAtStart, SettingsGroup.Start, RowKind.Switch, "settings.connectAtStart", null, All.ConnectAtStart),
        new(RowId.StartWithComputer, SettingsGroup.Start, RowKind.List, "settings.autoStart", "settings.autoStartHint", All.StartWithComputer),
        new(RowId.CloseToTray, SettingsGroup.Start, RowKind.Switch, "settings.closeToTray", "settings.closeToTrayHint", All.CloseToTray),
        new(RowId.UpdateNotice, SettingsGroup.Start, RowKind.Switch, "settings.checkUpdates", "settings.checkUpdatesHint", All.UpdateNotice),
        new(RowId.Previews, SettingsGroup.Start, RowKind.Switch, "settings.previews", "settings.previewsHint", All.UpdateChannel),

        new(RowId.Theme, SettingsGroup.Look, RowKind.Segments, "settings.theme", null, All.Theme),
        new(RowId.Language, SettingsGroup.Look, RowKind.List, "first.language", null, All.Language),
        new(RowId.TextSize, SettingsGroup.Look, RowKind.Segments, "settings.textSize", null, All.TextSize),
        new(RowId.SystemTitleBar, SettingsGroup.Look, RowKind.Switch, "settings.titleBar", null, All.SystemTitleBar),
        new(RowId.ReduceMotion, SettingsGroup.Look, RowKind.Switch, "settings.lessMovement", null, All.ReduceMotion),

        // Not a setting: the Windows firewall holds it, also for 3.x and the command line.
        new(RowId.TorOnly, SettingsGroup.Privacy, RowKind.Switch, "settings.torOnly", "settings.torOnlyHint"),
        new(RowId.ShareLan, SettingsGroup.Privacy, RowKind.Switch, "protect.share", "settings.shareHint", All.ShareLan) { Counts = Counts.ReconnectsTor },
        new(RowId.Addresses, SettingsGroup.Privacy, RowKind.Addresses, "protect.share", "settings.shareHint") { Under = RowId.ShareLan },
        new(RowId.ClearOnDisconnect, SettingsGroup.Privacy, RowKind.Switch, "settings.clearLog", "settings.clearLogHint", All.ClearOnDisconnect),
        new(RowId.ClearClipboard, SettingsGroup.Privacy, RowKind.Switch, "settings.clearCopied", "settings.clearCopiedHint", All.ClearClipboard),

        new(RowId.ImportAgain, SettingsGroup.Files, RowKind.Link, "settings.importAgain", "settings.importAgainHint"),
        new(RowId.SaveFile, SettingsGroup.Files, RowKind.Link, "settings.saveFile", "settings.saveFileHint"),
        new(RowId.LoadFile, SettingsGroup.Files, RowKind.Link, "settings.loadFile", "settings.loadFileHint"),
        new(RowId.DeleteAll, SettingsGroup.Files, RowKind.Link, "settings.deleteAll", "settings.deleteAllHint"),

        new(RowId.Coverage, SettingsGroup.Connection, RowKind.List, "mode.title", null, All.Coverage),
        new(RowId.ExitCountry, SettingsGroup.Connection, RowKind.List, "exit.title", null, All.ExitCountry),
        new(RowId.SystemProxy, SettingsGroup.Connection, RowKind.Switch, "protect.proxy", "protect.proxyHint", All.ProxyScope),
        new(RowId.OnlySocks, SettingsGroup.Connection, RowKind.Switch, "settings.onlySocks", "settings.onlySocksHint", All.ProxyScope) { Under = RowId.SystemProxy },
        new(RowId.Engine, SettingsGroup.Connection, RowKind.List, "settings.engine", null, All.Engine) { Counts = Counts.ReconnectsTor },

        new(RowId.Bridges, SettingsGroup.Bridges, RowKind.List, "way.title", null, All.Bridges) { Counts = Counts.ReconnectsTor },
        new(RowId.OwnBridges, SettingsGroup.Bridges, RowKind.Link, "settings.ownBridges", "settings.ownBridgesHint"),
        new(RowId.TryFirst, SettingsGroup.Bridges, RowKind.List, "settings.bridgeType", "settings.bridgeTypeHint", All.TryFirst) { Counts = Counts.ReconnectsTor },
        new(RowId.Fronts, SettingsGroup.Bridges, RowKind.Field, "settings.fronts", "settings.frontsHint", All.Fronts) { Counts = Counts.ReconnectsTor },
        new(RowId.AmpCache, SettingsGroup.Bridges, RowKind.Switch, "settings.ampCache", "settings.ampCacheHint", All.AmpCache) { Counts = Counts.ReconnectsTor },
        new(RowId.BridgeCountry, SettingsGroup.Bridges, RowKind.List, "settings.country", "first.countryHint", All.BridgeCountry) { Counts = Counts.ReconnectsTor },
        new(RowId.Timeout, SettingsGroup.Bridges, RowKind.List, "settings.timeout", null, All.Timeout) { Counts = Counts.FromNextTry },
        new(RowId.OnlySomePorts, SettingsGroup.Bridges, RowKind.Switch, "settings.somePorts", "settings.somePortsHint", All.AllowedPorts) { Counts = Counts.ReconnectsTor },
        new(RowId.AllowedPorts, SettingsGroup.Bridges, RowKind.Field, "settings.ports", null, All.AllowedPorts) { Counts = Counts.ReconnectsTor, Under = RowId.OnlySomePorts },

        new(RowId.SocksPort, SettingsGroup.Proxy, RowKind.Field, "settings.socksPort", null, All.SocksPort) { Counts = Counts.ReconnectsTor },
        new(RowId.HttpPort, SettingsGroup.Proxy, RowKind.Field, "settings.httpPort", null, All.HttpPort),
        new(RowId.ShareInterface, SettingsGroup.Proxy, RowKind.List, "settings.shareAddress", null, All.ShareInterface) { Counts = Counts.ReconnectsTor },
        new(RowId.UpstreamType, SettingsGroup.Proxy, RowKind.List, "settings.upstream", "settings.upstreamHint", All.UpstreamType) { Counts = Counts.ReconnectsTor },
        new(RowId.UpstreamAddress, SettingsGroup.Proxy, RowKind.Field, "settings.upstreamAddress", null, All.UpstreamAddress) { Counts = Counts.ReconnectsTor, Under = RowId.UpstreamType },
        new(RowId.UpstreamUser, SettingsGroup.Proxy, RowKind.Field, "settings.upstreamUser", "settings.optional", All.UpstreamLogin) { Counts = Counts.ReconnectsTor, Under = RowId.UpstreamType },
        new(RowId.UpstreamPassword, SettingsGroup.Proxy, RowKind.Password, "settings.upstreamPassword", "settings.passwordHint", All.UpstreamLogin) { Counts = Counts.ReconnectsTor, Under = RowId.UpstreamType },

        new(RowId.EntryCountry, SettingsGroup.Tor, RowKind.List, "settings.entryCountry", "settings.entryCountryHint", All.EntryCountry) { Counts = Counts.ReconnectsTor },
        new(RowId.EntryRelay, SettingsGroup.Tor, RowKind.Field, "settings.entryRelay", "settings.entryRelayHint", All.EntryRelay) { Counts = Counts.ReconnectsTor },
        new(RowId.ExitRelay, SettingsGroup.Tor, RowKind.Field, "settings.exitRelay", "settings.exitRelayHint", All.ExitRelay),
        new(RowId.ExitMayChange, SettingsGroup.Tor, RowKind.Switch, "settings.otherExit", "settings.otherExitHint", All.ExitMayChange) { Counts = Counts.FromNextConnection },
        new(RowId.CircuitMinutes, SettingsGroup.Tor, RowKind.List, "settings.newRoute", null, All.CircuitMinutes) { Counts = Counts.ReconnectsTor },
        new(RowId.TorIpv6, SettingsGroup.Tor, RowKind.List, "settings.relayIpv6", null, All.TorIpv6) { Counts = Counts.ReconnectsTor },
        new(RowId.TorPadding, SettingsGroup.Tor, RowKind.List, "settings.padding", null, All.TorPadding) { Counts = Counts.ReconnectsTor },

        new(RowId.Block, SettingsGroup.Tunnel, RowKind.Switch, "protect.block", null, All.Block),
        new(RowId.HomeNetwork, SettingsGroup.Tunnel, RowKind.Switch, "settings.homeNetwork", "settings.homeNetworkHint", All.HomeNetwork),
        new(RowId.TunnelStack, SettingsGroup.Tunnel, RowKind.List, "settings.stack", null, All.TunnelStack),
        new(RowId.TunnelMtu, SettingsGroup.Tunnel, RowKind.Field, "settings.packetSize", null, All.TunnelMtu),
        new(RowId.TunnelIpv6, SettingsGroup.Tunnel, RowKind.Switch, "settings.tunnelIpv6", null, All.TunnelIpv6),
        new(RowId.OwnEndings, SettingsGroup.Tunnel, RowKind.Field, "settings.endings", "settings.endingsHint", All.OwnEndings),

        new(RowId.AppRules, SettingsGroup.Rules, RowKind.Link, "settings.apps", "settings.appsHint", All.Apps),
        new(RowId.SiteRules, SettingsGroup.Rules, RowKind.Link, "settings.sites", "settings.sitesHint", All.Sites),
        new(RowId.MyCountryDirect, SettingsGroup.Rules, RowKind.Switch, "apps.country", null, All.MyCountryDirect),
    ];

    public static SettingsTab TabOf(SettingsGroup group) => group switch
    {
        <= SettingsGroup.Files => SettingsTab.General,
        <= SettingsGroup.Proxy => SettingsTab.Network,
        _ => SettingsTab.Advanced,
    };

    /// <summary>The key of the heading.</summary>
    public static string TitleOf(SettingsGroup group) => group switch
    {
        SettingsGroup.Start => "settings.groupStart",
        SettingsGroup.Look => "settings.groupLook",
        SettingsGroup.Privacy => "settings.groupPrivacy",
        SettingsGroup.Files => "settings.groupFiles",
        SettingsGroup.Connection => "settings.groupConnection",
        SettingsGroup.Bridges => "settings.groupBridges",
        SettingsGroup.Proxy => "settings.groupProxy",
        SettingsGroup.Tor => "settings.groupTor",
        SettingsGroup.Tunnel => "settings.groupTunnel",
        _ => "settings.groupRules",
    };

    /// <summary>
    /// The key of the name of a setting, also of one that has no row yet. A file can have it, and then the page has to say what
    /// changes. Null: nobody has given it a name.
    /// </summary>
    public static string? NameOf(Setting setting) => Rows.FirstOrDefault(row => row.Setting == setting)?.Title ?? ComesLater(setting);

    /// <summary>What needs a page or a function that is not there yet. A switch that does nothing would be a lie.</summary>
    private static string? ComesLater(Setting setting) =>
        setting == All.Notifications ? "settings.notifications"
        : setting == All.Volunteer ? "settings.volunteer"
        : setting == All.VolunteerCapacity ? "settings.volunteerPeople"
        : null;
}
