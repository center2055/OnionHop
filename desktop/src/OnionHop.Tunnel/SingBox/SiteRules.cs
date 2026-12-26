using System.Collections.Immutable;

namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// The chosen sites, each group as the part of a rule that fits it. A country or category without its list has none: no
/// list may stop a connect (#68).
/// </summary>
internal sealed class SiteRules(ImmutableArray<SiteRoute> sites)
{
    /// <summary>Every list once, for the part of the file that says where it lies.</summary>
    public IReadOnlyList<string> Lists { get; } = [.. sites.SelectMany(site => site.Lists).Select(list => list.Name).Distinct()];

    /// <summary>Domains and categories. Their name is enough to decide.</summary>
    public IReadOnlyList<Rule> ByName(TrafficPath? path = null)
    {
        string[] domains = [.. Of(SiteKind.Domain, path).Select(site => site.Value)];
        return [.. domains.Length > 0 ? [new Rule { DomainSuffix = domains }] : Array.Empty<Rule>(), .. InLists(SiteKind.Category, path)];
    }

    /// <summary>Ranges and countries. Here only the real address of a site decides.</summary>
    public IReadOnlyList<Rule> ByAddress(TrafficPath? path = null)
    {
        string[] ranges = [.. Of(SiteKind.AddressRange, path).Select(site => site.Value)];
        return [.. ranges.Length > 0 ? [new Rule { IpCidr = ranges }] : Array.Empty<Rule>(), .. InLists(SiteKind.Country, path)];
    }

    private IEnumerable<Rule> InLists(SiteKind kind, TrafficPath? path)
    {
        string[] lists = [.. Of(kind, path).SelectMany(site => site.Lists).Select(list => list.Name).Distinct()];
        return lists.Length > 0 ? [new Rule { RuleSet = lists }] : [];
    }

    private IEnumerable<SiteRoute> Of(SiteKind kind, TrafficPath? path) => sites.Where(site => site.Kind == kind && (path is null || site.Path == path));
}
