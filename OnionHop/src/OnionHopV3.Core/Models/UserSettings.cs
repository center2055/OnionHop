namespace OnionHopV3.Core.Models;

public sealed class UserSettings
{
    /// <summary>What to save as <see cref="BridgeTypeDefaultsVersion"/> next to a bridge type set by this version.</summary>
    public const int CurrentBridgeTypeDefaultsVersion = 1;

    public int UiSchemaVersion { get; set; }
    public bool AutoConnect { get; set; }
    public string? AutoStartMode { get; set; }
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool AutoUpdate { get; set; }
    public bool KillSwitchEnabled { get; set; }
    public string? ThemeMode { get; set; }
    public bool IsDarkMode { get; set; }
    public bool UseNativeTheme { get; set; }
    public string? SelectedLocation { get; set; }
    public string? SelectedEntryLocation { get; set; }
    public string? EntryNodeFingerprint { get; set; }
    public string? MiddleNodeFingerprint { get; set; }
    public string? ExitNodeFingerprint { get; set; }
    public string? SelectedConnectionMode { get; set; }
    public bool UseHybridRouting { get; set; }
    public bool? SmartConnectEnabled { get; set; }
    public bool UseTorBridges { get; set; }
    public bool UseCensoredMode { get; set; }
    public string? SelectedBridgeType { get; set; }
    // 1 once the default of "automatic" has been applied. An "obfs4" saved before that was the old
    // default for everyone, and Smart Connect ignored it; one saved afterwards is a choice. Whoever
    // sets SelectedBridgeType sets this too; whoever only passes the settings on leaves it as it is.
    public int? BridgeTypeDefaultsVersion { get; set; }
    public string? BridgeSourceMode { get; set; }
    public string? CustomBridges { get; set; }
    // One-time issue #70 migration marker: saved custom bridge lines used to override every bridge
    // source implicitly; once migrated they only apply when the explicit "Custom list" source is set.
    public bool? CustomBridgeSourceMigrated { get; set; }
    public string? CustomSniHosts { get; set; }
    public bool UseSnowflakeAmp { get; set; }
    public string? SnowflakeAmpCache { get; set; }
    public string? TorIpv6Mode { get; set; }
    public string? HardwareAccelerationMode { get; set; }
    public string? ConnectionPaddingMode { get; set; }
    public string? SelectedDnsProvider { get; set; }
    public string? CustomDohHost { get; set; }
    public string? CustomDohPath { get; set; }
    public string? ProxyScopeMode { get; set; }
    // Upstream proxy that Tor dials through (lets OnionHop run behind another SOCKS5/HTTPS proxy).
    public bool? UpstreamProxyEnabled { get; set; }
    public bool? UpstreamProxyUseHttps { get; set; }
    public string? UpstreamProxyHost { get; set; }
    public string? UpstreamProxyPort { get; set; }
    public string? UpstreamProxyUsername { get; set; }
    // Encrypted at rest (DPAPI on Windows). In memory it is plaintext; only the on-disk form is protected.
    [System.Text.Json.Serialization.JsonConverter(typeof(ProtectedStringJsonConverter))]
    public string? UpstreamProxyPassword { get; set; }
    // Desired post-connect system-proxy state for Proxy Mode (null defaults to enabled).
    public bool? SystemProxyEnabledByDefault { get; set; }
    // 1 once an "off" from before 3.13 has been switched on: until then "off" was saved for nearly everyone
    // without being chosen. One saved afterwards is a choice.
    public int? SystemProxyDefaultsVersion { get; set; }
    public int? PreferredSocksPort { get; set; }
    public int? PreferredHttpPort { get; set; }
    public bool AllowLanProxyAccess { get; set; }
    public string? TunCoreMode { get; set; }
    public string? TunStackMode { get; set; }
    // 1 once the Linux default of gVisor (#97) has been applied: a "Mixed" saved before that was
    // the old default, not a choice, and is switched once. One saved afterwards is a choice.
    public int? TunStackDefaultsVersion { get; set; }
    public int? TunMtu { get; set; }
    public bool? TunStrictRoute { get; set; }
    public bool? TunDisableIpv6 { get; set; }
    public int? ConnectionTimeoutSeconds { get; set; }
    public bool RestrictedFirewallMode { get; set; }
    public string? AllowedPorts { get; set; }
    public bool OnionDnsProxyEnabled { get; set; }
    public bool? StrictManualEntryNodeFingerprint { get; set; }
    public bool? StrictManualMiddleNodeFingerprint { get; set; }
    public bool? StrictManualExitNodeFingerprint { get; set; }
    public bool ShowAdvancedHomeConnectionDetails { get; set; }
    public int? MaxCircuitInactivityMinutes { get; set; }
    public bool OpenConnectedPageEnabled { get; set; }
    public string? ConnectedPageUrl { get; set; }
    public bool OpenDisconnectedPageEnabled { get; set; }
    public string? DisconnectedPageUrl { get; set; }
    public bool EnableDiscordStatus { get; set; }
    public bool? HybridRouteAllWebTraffic { get; set; }
    public bool? HybridBlockQuicForTorApps { get; set; }
    public bool? BlockUdpTraffic { get; set; }
    public string? HybridTorApps { get; set; }
    public string? HybridBypassApps { get; set; }
    // TUN/VPN routing rules (issue #55): domains / IP ranges to send direct (bypass Tor) or block.
    public string? BypassRoutingRules { get; set; }
    public string? BlockRoutingRules { get; set; }
    // TUN/VPN country routing (issue #55): ISO country codes to keep direct (bypass Tor) or block.
    public string? BypassCountries { get; set; }
    public string? BlockCountries { get; set; }
    // TUN/VPN domain-category routing (issue #55): sing-geosite categories to keep direct or block.
    public string? BypassSiteCategories { get; set; }
    public string? BlockSiteCategories { get; set; }
    public string? LanguageCode { get; set; }
    public string? AccentColor { get; set; }
    /// <summary>The "Text size" setting in percent (100, 115, 130, 150); null means 100.</summary>
    public int? TextScalePercent { get; set; }
    public string? TorEngineMode { get; set; }
    public string? RelayRefreshInterval { get; set; }
    public string? UpdateChannel { get; set; }
    // 1 once the update notice has been switched on: up to 3.12 the check was off by default and showed nothing
    // when it was on, so an "off" saved before that was no choice. One saved afterwards is.
    public int? UpdateCheckDefaultsVersion { get; set; }
    /// <summary>The newest release GitHub has named, such as "v3.14". Shown again after a restart.</summary>
    public string? LatestReleaseTag { get; set; }
    /// <summary>The release whose notice the user has hidden.</summary>
    public string? HiddenReleaseTag { get; set; }
    /// <summary>When GitHub last answered the update check. Tries without an answer do not count.</summary>
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }
    public bool ClearSessionDataOnDisconnect { get; set; }
    public bool? DnsLeakProtectionEnabled { get; set; }
    public bool ClipboardProtectionEnabled { get; set; }

    // Opt-in (default false): when true, OnionHop installs an at-logon scheduled task that keeps an
    // elevated helper running so TUN/VPN mode does not prompt for UAC on every connect. When false,
    // no startup task is installed and any leftover task is removed.
    public bool PersistentAdminHelperEnabled { get; set; }

    // Snowflake proxy (volunteer as a Snowflake bridge).
    public bool SnowflakeProxyAutoStart { get; set; }
    public int? SnowflakeProxyCapacity { get; set; }
}
