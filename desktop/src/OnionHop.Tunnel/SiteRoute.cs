using System.Collections.Immutable;

namespace OnionHop.Tunnel;

/// <summary>The way of one group of sites. Only countries and categories have lists.</summary>
public sealed record SiteRoute(SiteKind Kind, string Value, TrafficPath Path, ImmutableArray<SiteList> Lists);

public enum SiteKind
{
    /// <summary>A domain and everything below it.</summary>
    Domain,

    /// <summary>One address, or a range such as 192.0.2.0/24.</summary>
    AddressRange,

    /// <summary>Two letters.</summary>
    Country,

    /// <summary>A group of the public site lists, such as "category-ads-all".</summary>
    Category,
}

/// <summary>
/// A list for the tunnel program, sent as content: the helper never opens a path that the app names. Whoever builds a plan
/// leaves out a list that is missing or too large, because no list may stop a connect (#68). The name, such as
/// "geosite-category-ads-all", becomes a file name on the helper's side.
/// </summary>
public sealed record SiteList(string Name, ReadOnlyMemory<byte> Content)
{
    /// <summary>The largest list in December 2026 has 0.17 MB.</summary>
    public const int MaxBytes = 1024 * 1024;

    /// <summary>The list that belongs to a country or a category, as the public collection calls it. Null: this kind needs none.</summary>
    public static string? NameFor(SiteKind kind, string value) => kind switch
    {
        SiteKind.Country => $"geoip-{value.ToLowerInvariant()}",
        SiteKind.Category => $"geosite-{value}",
        _ => null,
    };
}
