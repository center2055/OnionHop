using System.Collections.Immutable;
using OnionHop.Core.Bridges;

namespace OnionHop.Core.Settings;

// The names of the values are the words in the file and on the command line. A changed name loses what people have chosen.

/// <summary>What uses Tor.</summary>
public enum CoverageMode
{
    Browser,
    Apps,
    Computer,
}

public enum StartWithComputer
{
    Off,
    Window,
    Tray,
}

/// <summary>How bridges are used. A kind means: only this one.</summary>
public enum BridgeUse
{
    Automatic,

    /// <summary>Any kind, but never a direct try.</summary>
    Always,

    Never,
    Obfs4,
    WebTunnel,
    Snowflake,
    Meek,
    Plain,

    /// <summary>The user's own bridges and nothing else (#70).</summary>
    Own,
}

/// <summary>Who is told about the proxy in "Only my browser".</summary>
public enum ProxyScope
{
    /// <summary>The system, and so all programs that ask it.</summary>
    System,

    /// <summary>The system, but only for SOCKS.</summary>
    Socks,

    /// <summary>Nobody. The user enters the ports by hand.</summary>
    Local,
}

public enum UpstreamProxyType
{
    None,
    Socks5,
    Https,
}

public enum Theme
{
    System,
    Light,
    Dark,
}

public enum UpdateChannel
{
    Stable,
    Preview,
}

/// <summary>A harmless name under which snowflake and meek are seen by the provider, chosen by the user.</summary>
public sealed record OwnFront(string Name, bool IsOn)
{
    /// <summary>All names in a text that somebody has pasted, also from web addresses. Everything else in it is left out.</summary>
    public static ImmutableArray<OwnFront> Read(string text) => [.. FrontRules.ReadNames(text).Select(name => new OwnFront(name, IsOn: true))];
}
