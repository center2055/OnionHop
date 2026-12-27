using OnionHop.App.Languages;
using OnionHop.Core.Bridges;
using OnionHop.Core.Settings;

namespace OnionHop.App.Home;

/// <summary>The kinds of bridges by the names that Tor Browser and OnionHop 3 have for them. They are the same in every language.</summary>
internal static class BridgeKinds
{
    /// <summary>Those that the user can choose, in the order of the page Bridges.</summary>
    public static IReadOnlyList<BridgeUse> Uses { get; } = [BridgeUse.Obfs4, BridgeUse.WebTunnel, BridgeUse.Snowflake, BridgeUse.Meek, BridgeUse.Plain];

    /// <summary>Null: the choice is no single kind.</summary>
    public static Transport? KindOf(BridgeUse use) => use switch
    {
        BridgeUse.Obfs4 => Transport.Obfs4,
        BridgeUse.WebTunnel => Transport.WebTunnel,
        BridgeUse.Snowflake => Transport.Snowflake,
        BridgeUse.Meek => Transport.Meek,
        BridgeUse.Plain => Transport.Plain,
        _ => null,
    };

    /// <summary>What to try when a choice is too narrow. Whoever never wanted to reach Tor directly still does not.</summary>
    public static BridgeUse WiderThan(BridgeUse use) => use is BridgeUse.Automatic or BridgeUse.Never ? BridgeUse.Automatic : BridgeUse.Always;

    public static string NameOf(Transport kind, Texts texts) => kind switch
    {
        Transport.Direct => texts["tries.direct"],
        Transport.Obfs4 => "obfs4",
        Transport.WebTunnel => "WebTunnel",
        Transport.Snowflake => "Snowflake",
        Transport.Meek => "meek",
        Transport.Plain => "Vanilla",
        _ => "dnstt",
    };

    /// <summary>What the provider sees of it.</summary>
    public static string? TipOf(Transport? kind, Texts texts) => kind switch
    {
        Transport.Obfs4 => texts["kind.obfs"],
        Transport.WebTunnel => texts["kind.webTunnel"],
        Transport.Snowflake => texts["kind.snowflake"],
        Transport.Meek => texts["kind.meek"],
        Transport.Plain => texts["kind.plain"],
        _ => null,
    };
}
