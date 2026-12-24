namespace OnionHop.Core.Bridges;

/// <summary>The ways into the Tor network.</summary>
public enum Transport
{
    /// <summary>No bridge.</summary>
    Direct,

    Obfs4,
    WebTunnel,
    Snowflake,
    Meek,
    Dnstt,

    /// <summary>A bridge without disguise: a relay that is not in the public list. Tor and Android call it vanilla.</summary>
    Plain,
}

public static class TransportNames
{
    /// <summary>The first word of a bridge line. Null where a line has none.</summary>
    public static string? TorName(this Transport transport) => transport switch
    {
        Transport.Obfs4 => "obfs4",
        Transport.WebTunnel => "webtunnel",
        Transport.Snowflake => "snowflake",
        Transport.Meek => "meek_lite",
        Transport.Dnstt => "dnstt",
        _ => null,
    };
}
