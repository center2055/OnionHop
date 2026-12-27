using System.Collections.Frozen;
using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Core.Settings;

/// <summary>
/// Every setting, defined once. Tor-only mode is missing on purpose: Windows Firewall says whether it is on, not a file.
/// </summary>
public static class SettingsRegistry
{
    // What uses Tor

    public static Setting<CoverageMode> Coverage { get; } = new("coverage.mode", Forms.Word<CoverageMode>(), CoverageMode.Browser)
    {
        IsSimple = true,
        FromV3 = OldRules.Coverage,
    };

    public static Setting<ImmutableArray<AppRule>> Apps { get; } = new("apps.rules", Forms.Lines(RuleForms.App, RuleForms.IdentityOf), [])
    {
        FromV3 = OldRules.Apps,
    };

    public static Setting<ImmutableArray<SiteRule>> Sites { get; } = new("sites.rules", Forms.Lines(RuleForms.Site, RuleForms.IdentityOf), [])
    {
        FromV3 = OldRules.Sites,
    };

    public static Setting<bool> MyCountryDirect { get; } = new("sites.myCountryDirect", Forms.Switch, false);

    /// <summary>
    /// Whether printers and other devices at home are reached directly. Off: they are not reached at all, because Tor cannot
    /// reach them either.
    /// </summary>
    public static Setting<bool> HomeNetwork { get; } = new("coverage.homeNetwork", Forms.Switch, true);

    // Start and window

    public static Setting<bool> ConnectAtStart { get; } = new("start.connect", Forms.Switch, false)
    {
        IsSimple = true,
        FromV3 = old => old.Switch("AutoConnect"),
    };

    public static Setting<StartWithComputer> StartWithComputer { get; } = new("start.withComputer", Forms.Word<StartWithComputer>(), Settings.StartWithComputer.Off)
    {
        IsSimple = true,
        FromV3 = OldWords.StartWithComputer,
    };

    public static Setting<bool> CloseToTray { get; } = new("window.closeToTray", Forms.Switch, true)
    {
        IsSimple = true,
        FromV3 = old => old.Switch("MinimizeToTray"),
    };

    public static Setting<bool> SystemTitleBar { get; } = new("window.systemTitleBar", Forms.Switch, false)
    {
        FromV3 = OldWords.SystemTitleBar,
    };

    public static Setting<string?> Language { get; } =
        new("look.language", Forms.OrAutoText(Forms.Language), (string?)null)
        {
            IsSimple = true,
            FromV3 = OldWords.Language,
        };

    public static Setting<Theme> Theme { get; } = new("look.theme", Forms.Word<Theme>(), Settings.Theme.System)
    {
        IsSimple = true,
        FromV3 = OldWords.Theme,
    };

    /// <summary>In percent.</summary>
    public static Setting<int> TextSize { get; } = new("look.textSize", Forms.OneOf(100, 125, 150), 100)
    {
        IsSimple = true,
        FromV3 = OldWords.TextSize,
    };

    public static Setting<bool> ReduceMotion { get; } = new("look.reduceMotion", Forms.Switch, false);

    public static Setting<bool> Notifications { get; } = new("notifications.show", Forms.Switch, true);

    // Protection

    /// <summary>On for new users. It only counts for apps and the whole computer.</summary>
    public static Setting<bool> Block { get; } = new("protection.block", Forms.Switch, true)
    {
        IsSimple = true,
        FromV3 = old => old.Switch("KillSwitchEnabled"),
    };

    public static Setting<bool> ClearOnDisconnect { get; } = new("privacy.clearOnDisconnect", Forms.Switch, false)
    {
        FromV3 = old => old.Switch("ClearSessionDataOnDisconnect"),
    };

    public static Setting<bool> ClearClipboard { get; } = new("privacy.clearClipboard", Forms.Switch, false)
    {
        FromV3 = old => old.Switch("ClipboardProtectionEnabled"),
    };

    // Bridges

    public static Setting<BridgeUse> Bridges { get; } = new("bridges.use", Forms.Word<BridgeUse>(), BridgeUse.Automatic)
    {
        IsSimple = true,
        FromV3 = OldBridgeChoice.Use,
    };

    /// <summary>Only counts with automatic bridges.</summary>
    public static Setting<Transport?> TryFirst { get; } = new(
        "bridges.tryFirst",
        Forms.OrAuto(Forms.Word(Transport.Obfs4, Transport.WebTunnel, Transport.Snowflake, Transport.Meek, Transport.Plain)),
        (Transport?)null)
    {
        FromV3 = OldBridgeChoice.TryFirst,
    };

    public static Setting<ImmutableArray<OwnFront>> Fronts { get; } =
        new("bridges.fronts", Forms.Lines(Forms.Front, front => front.Name.ToUpperInvariant()), [])
        {
            FromV3 = OldBridgeChoice.Fronts,
        };

    /// <summary>Where the user is. Null: OnionHop guesses.</summary>
    public static Setting<string?> BridgeCountry { get; } = new("bridges.country", Forms.OrAutoText(Forms.Country), (string?)null);

    public static Setting<bool> AmpCache { get; } = new("bridges.ampCache", Forms.Switch, false)
    {
        FromV3 = old => old.Switch("UseSnowflakeAmp"),
    };

    // Connect and route

    /// <summary>In seconds for each try. 0 is no limit.</summary>
    public static Setting<int?> Timeout { get; } = new("connect.timeout", Forms.OrAuto(Forms.Number(10, 3600, also: 0)), (int?)null)
    {
        FromV3 = OldWords.Timeout,
    };

    /// <summary>The only ports that this network lets out. Empty: all.</summary>
    public static Setting<ImmutableArray<int>> AllowedPorts { get; } =
        new("connect.allowedPorts", Forms.Lines(Forms.Port, Forms.Port.Write), [])
        {
            FromV3 = OldWords.AllowedPorts,
        };

    public static Setting<string?> ExitCountry { get; } = new("route.exitCountry", Forms.OrAutoText(Forms.Country), (string?)null)
    {
        IsSimple = true,
        FromV3 = old => OldWords.Country(old, "SelectedLocation"),
    };

    public static Setting<string?> EntryCountry { get; } = new("route.entryCountry", Forms.OrAutoText(Forms.Country), (string?)null)
    {
        FromV3 = old => OldWords.Country(old, "SelectedEntryLocation"),
    };

    /// <summary>Counts more than the country.</summary>
    public static Setting<string?> EntryRelay { get; } = new("route.entryRelay", Forms.OrAutoText(Forms.Relay), (string?)null)
    {
        FromV3 = old => old.Text("EntryNodeFingerprint"),
    };

    /// <summary>Counts more than the country.</summary>
    public static Setting<string?> ExitRelay { get; } = new("route.exitRelay", Forms.OrAutoText(Forms.Relay), (string?)null)
    {
        FromV3 = old => old.Text("ExitNodeFingerprint"),
    };

    /// <summary>Whether another exit may be used while the chosen relay is gone.</summary>
    public static Setting<bool> ExitMayChange { get; } = new("route.exitMayChange", Forms.Switch, false)
    {
        FromV3 = old => old.Switch("StrictManualExitNodeFingerprint", isOpposite: true),
    };

    // Proxy and sharing

    public static Setting<ProxyScope> ProxyScope { get; } = new("proxy.scope", Forms.Word<ProxyScope>(), Settings.ProxyScope.System)
    {
        FromV3 = OldWords.ProxyScope,
    };

    public static Setting<int> SocksPort { get; } = new("proxy.socksPort", Forms.OwnPort, Contracts.LocalPorts.Socks)
    {
        FromV3 = old => old.Text("PreferredSocksPort"),
    };

    public static Setting<int> HttpPort { get; } = new("proxy.httpPort", Forms.OwnPort, Contracts.LocalPorts.Http)
    {
        FromV3 = old => old.Text("PreferredHttpPort"),
    };

    public static Setting<bool> ShareLan { get; } = new("sharing.lan", Forms.Switch, false)
    {
        IsSimple = true,
        FromV3 = old => old.Switch("AllowLanProxyAccess"),
    };

    /// <summary>The name of a network adapter or one of its addresses. Null: all.</summary>
    public static Setting<string?> ShareInterface { get; } = new("sharing.interface", Forms.OrAutoText(Forms.AnyText), (string?)null);

    public static Setting<ProxyAddress?> UpstreamAddress { get; } =
        new("upstreamProxy.address", Forms.OrAutoText(ProxyForms.Address), (ProxyAddress?)null)
        {
            FromV3 = OldWords.UpstreamAddress,
        };

    public static Setting<UpstreamProxyType> UpstreamType { get; } =
        new("upstreamProxy.type", Forms.Word<UpstreamProxyType>(), UpstreamProxyType.None)
        {
            FromV3 = OldWords.UpstreamType,
            OnlyTogetherWith = UpstreamAddress,
        };

    public static Setting<ProxyLogin?> UpstreamLogin { get; } =
        new("upstreamProxy.login", Forms.OrAutoText(ProxyForms.Login), (ProxyLogin?)null)
        {
            IsSecret = true,
            FromV3 = OldWords.UpstreamLogin,
            OnlyTogetherWith = UpstreamAddress,
        };

    // Tunnel

    /// <summary>
    /// On Linux ufw and firewalld block what the other two hand to the system (#97). On Windows it is always the same one.
    /// </summary>
    public static Setting<StackKind> TunnelStack { get; } = new(
        "tunnel.stack",
        Forms.Word<StackKind>(),
        system => system == SystemKind.MacOS ? StackKind.System : StackKind.Gvisor)
    {
        FromV3 = OldWords.TunnelStack,
    };

    public static Setting<int?> TunnelMtu { get; } =
        new("tunnel.mtu", Forms.OrAuto(Forms.Number(PlanCheck.SmallestPacket, PlanCheck.LargestPacket)), (int?)null)
        {
            FromV3 = old => old.Text("TunMtu"),
        };

    public static Setting<bool> TunnelIpv6 { get; } = new("tunnel.ipv6", Forms.Switch, true)
    {
        FromV3 = old => old.Switch("TunDisableIpv6", isOpposite: true),
    };

    /// <summary>
    /// The endings of names in the own network, such as "corp.example". What common routers say themselves needs no entry.
    /// </summary>
    public static Setting<ImmutableArray<string>> OwnEndings { get; } = new("names.ownEndings", Forms.Lines(RuleForms.Ending, ending => ending), []);

    // Tor

    public static Setting<TorEngineKind> Engine { get; } = new("tor.engine", Forms.Word<TorEngineKind>(), TorEngineKind.Classic)
    {
        FromV3 = OldWords.Engine,
    };

    public static Setting<bool?> TorIpv6 { get; } = new("tor.ipv6", Forms.OrAuto(Forms.Switch), (bool?)null)
    {
        FromV3 = old => OldWords.OnOffOrAuto(old, "TorIpv6Mode"),
    };

    public static Setting<bool?> TorPadding { get; } = new("tor.padding", Forms.OrAuto(Forms.Switch), (bool?)null)
    {
        FromV3 = old => OldWords.OnOffOrAuto(old, "ConnectionPaddingMode"),
    };

    public static Setting<int> CircuitMinutes { get; } = new("tor.circuitMinutes", Forms.Number(5, 120), 10)
    {
        FromV3 = OldWords.CircuitMinutes,
    };

    // Updates and helping others

    public static Setting<bool> UpdateNotice { get; } = new("updates.notify", Forms.Switch, true)
    {
        IsSimple = true,
        FromV3 = OldWords.UpdateNotice,
    };

    /// <summary>Null: nobody has chosen, so a preview hears of previews and a finished version of finished ones.</summary>
    public static Setting<UpdateChannel?> UpdateChannel { get; } = new("updates.channel", Forms.OrAuto(Forms.Word<UpdateChannel>()), (UpdateChannel?)null)
    {
        FromV3 = OldWords.UpdateChannel,
    };

    public static Setting<bool> Volunteer { get; } = new("volunteer.autoStart", Forms.Switch, false)
    {
        FromV3 = old => old.Switch("SnowflakeProxyAutoStart"),
    };

    /// <summary>So many people at the same time. 0 is no limit.</summary>
    public static Setting<int> VolunteerCapacity { get; } = new("volunteer.capacity", Forms.Number(0, 1000), 0)
    {
        FromV3 = OldWords.VolunteerCapacity,
    };

    /// <summary>In the order in which a list shows them.</summary>
    public static ImmutableArray<Setting> All { get; } =
    [
        Coverage, Apps, Sites, MyCountryDirect, HomeNetwork,
        ConnectAtStart, StartWithComputer, CloseToTray, SystemTitleBar, Language, Theme, TextSize, ReduceMotion, Notifications,
        Block, ClearOnDisconnect, ClearClipboard,
        Bridges, TryFirst, Fronts, BridgeCountry, AmpCache,
        ExitCountry, EntryCountry, EntryRelay, ExitRelay, ExitMayChange, Timeout, AllowedPorts,
        ProxyScope, SocksPort, HttpPort, ShareLan, ShareInterface, UpstreamType, UpstreamAddress, UpstreamLogin,
        TunnelStack, TunnelMtu, TunnelIpv6, OwnEndings,
        Engine, TorIpv6, TorPadding, CircuitMinutes,
        UpdateNotice, UpdateChannel, Volunteer, VolunteerCapacity,
    ];

    private static readonly FrozenDictionary<string, Setting> ByKey = All.ToFrozenDictionary(setting => setting.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Null: no setting has this name.</summary>
    public static Setting? Find(string key) => ByKey.GetValueOrDefault(key);
}
