using OnionHop.Core.Settings;

namespace OnionHop.App.Settings;

/// <summary>The three parts of the page, as in OnionHop 3.</summary>
internal enum SettingsTab
{
    General,
    Network,
    Advanced,
}

/// <summary>The cards, from the top of the first part to the foot of the last one.</summary>
internal enum SettingsGroup
{
    Start,
    Look,
    Privacy,
    Files,
    Connection,
    Bridges,
    Proxy,
    Tor,
    Tunnel,
    Rules,
}

internal enum RowKind
{
    Switch,
    List,
    Segments,
    Field,

    /// <summary>Shows only that something is there.</summary>
    Password,

    /// <summary>Opens another page or a question.</summary>
    Link,

    /// <summary>What other devices have to type in.</summary>
    Addresses,
}

/// <summary>When a changed value counts while a connection stands.</summary>
internal enum Counts
{
    AtOnce,

    /// <summary>Tor has to connect again for it, which takes a moment.</summary>
    ReconnectsTor,

    FromNextTry,
    FromNextConnection,
}

/// <summary>Every row by its name. Two of them can stand for the same setting.</summary>
internal enum RowId
{
    ConnectAtStart,
    StartWithComputer,
    CloseToTray,
    UpdateNotice,
    Previews,
    Theme,
    Language,
    TextSize,
    SystemTitleBar,
    ReduceMotion,
    TorOnly,
    ShareLan,
    Addresses,
    ClearOnDisconnect,
    ClearClipboard,
    ImportAgain,
    SaveFile,
    LoadFile,
    DeleteAll,
    Coverage,
    ExitCountry,
    SystemProxy,
    OnlySocks,
    Engine,
    Bridges,
    OwnBridges,
    TryFirst,
    Fronts,
    AmpCache,
    BridgeCountry,
    Timeout,
    OnlySomePorts,
    AllowedPorts,
    SocksPort,
    HttpPort,
    ShareInterface,
    UpstreamType,
    UpstreamAddress,
    UpstreamUser,
    UpstreamPassword,
    EntryCountry,
    EntryRelay,
    ExitRelay,
    ExitMayChange,
    CircuitMinutes,
    TorIpv6,
    TorPadding,
    Block,
    HomeNetwork,
    TunnelStack,
    TunnelMtu,
    TunnelIpv6,
    OwnEndings,
    AppRules,
    SiteRules,
    MyCountryDirect,
}

/// <summary>One line of the page, as it always is.</summary>
/// <param name="Id">Its name in the code.</param>
/// <param name="Group">The card that it stands in.</param>
/// <param name="Kind">What stands at its end.</param>
/// <param name="Title">The key of its title.</param>
/// <param name="Hint">The key of what stands below the title. Null: nothing, or something that depends on the settings.</param>
/// <param name="Setting">What it shows and changes. Null: it leads somewhere, or the state of this computer is what counts.</param>
internal sealed record SettingsRow(RowId Id, SettingsGroup Group, RowKind Kind, string Title, string? Hint = null, Setting? Setting = null)
{
    public Counts Counts { get; init; }

    /// <summary>The row above it to which it belongs.</summary>
    public RowId? Under { get; init; }
}
