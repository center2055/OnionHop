using System.Collections.Immutable;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// One server that a bridge test goes to. The provider can see each of them, so many lines with the same front are one
/// contact, and there is a limit for all kinds together (3.x contacted up to 80).
/// </summary>
internal abstract record Contact(Transport Kind)
{
    /// <summary>The bridge itself.</summary>
    public sealed record Bridge(BridgeLine Line) : Contact(Line.Transport);

    /// <summary>The way to a Snowflake or meek bridge, with the name that the bridge program really sends (3.9, 3.10).</summary>
    public sealed record Front(Transport Kind, FrontCheck Check) : Contact(Kind);

    /// <summary>The way to a Snowflake bridge through an AMP cache behind a front.</summary>
    public sealed record Cache(Transport Kind, FrontCheck Check, string Path) : Contact(Kind);

    /// <summary>For Snowflake and meek without a front that could be tried.</summary>
    public sealed record Host(Transport Kind, string Name) : Contact(Kind);

    /// <summary>Whom to ask about this bridge. One answer is enough. Empty if there is no program for the kind.</summary>
    public static ImmutableArray<Contact> For(BridgeLine line) => line.Transport switch
    {
        Transport.Obfs4 or Transport.WebTunnel or Transport.Plain => [new Bridge(line)],
        Transport.Snowflake when line.CachedPage() is { } page => [.. line.ContactHosts().Select(front => new Cache(line.Transport, new FrontCheck(front, page.Host), page.Path))],
        Transport.Snowflake or Transport.Meek => line.FrontChecks() is { IsEmpty: false } checks
            ? [.. checks.Select(check => new Front(line.Transport, check))]
            : [.. line.ContactHosts().Select(host => new Host(line.Transport, host))],
        _ => [],
    };

    /// <summary>All contacts for these bridges, each once. The kinds take turns, so that every kind gets its share of the limit.</summary>
    public static ImmutableArray<Contact> For(IEnumerable<BridgeLine> lines, int most) =>
    [
        .. lines.SelectMany(line => For(line)).Distinct()
            .GroupBy(contact => contact.Kind)
            .SelectMany(kind => kind.Index())
            .OrderBy(contact => contact.Index)
            .Select(contact => contact.Item)
            .Take(most),
    ];
}
