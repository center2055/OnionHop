using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Sites;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>What a line of the lists says. A rule has only the path of a program or a code, and nobody knows a program by those.</summary>
internal static class RuleNames
{
    /// <summary>What the public collection calls the list of ads and trackers.</summary>
    public const string Ads = "category-ads-all";

    /// <param name="app">How the rule finds the program.</param>
    /// <param name="seen">What is known on this computer. One program has the name that its maker gives it, several in one folder have that of the folder.</param>
    public static string Of(AppMatcher app, ImmutableArray<AppEntry> seen)
    {
        var names = seen.Where(entry => RuleLists.IsSame(entry.Matcher, app)).Select(entry => entry.Name).Distinct().ToList();
        return names is [var name] ? name : AppPlace.NameOf(app);
    }

    public static RuleUi Of(AppRule rule, ImmutableArray<AppEntry> seen, Texts texts)
    {
        var (app, isPath) = (rule.App, rule.App.Kind is MatchKind.ExactPath or MatchKind.AppFolder);
        return Line(Of(app, seen), DetailOf(app, texts), rule.Path, texts) with { Place = isPath ? app.Value : null };
    }

    /// <param name="rule">For a website.</param>
    /// <param name="stateOf">Of the list that the rule needs.</param>
    /// <param name="leftOut">Lists that the connection goes without.</param>
    /// <param name="texts">The words.</param>
    public static RuleUi Of(SiteRule rule, Func<string, SiteListState> stateOf, ImmutableArray<string> leftOut, Texts texts)
    {
        var line = Line(NameOf(rule, texts), texts[KindKey(rule)], rule.Path, texts) with { IsWebsite = true };
        return SiteList.NameFor(rule.Kind, rule.Value) is { } list ? line with { Problem = ProblemOf(stateOf(list), leftOut.Contains(list), texts) } : line;
    }

    /// <param name="state">What is known about the list.</param>
    /// <param name="isLeftOut">The connection goes without it, so it has come since then, or it was broken.</param>
    /// <param name="texts">The words.</param>
    public static string? ProblemOf(SiteListState state, bool isLeftOut, Texts texts) => state switch
    {
        SiteListState.DoesNotExist => texts["apps.listUnknown"],
        SiteListState.NotYet => texts["apps.listMissing"],
        _ => isLeftOut ? texts["apps.listLeftOut"] : null,
    };

    private static string NameOf(SiteRule rule, Texts texts) => rule.Kind switch
    {
        SiteKind.Country => texts.Language.CountryName(rule.Value.ToUpperInvariant()),
        SiteKind.Category when rule.Value == Ads => texts["apps.ads"],
        _ => rule.Value,
    };

    private static string KindKey(SiteRule rule) => rule.Kind switch
    {
        SiteKind.AddressRange => rule.Value.Contains('/') ? "apps.range" : "apps.address",
        SiteKind.Country => "apps.countryRule",
        SiteKind.Category => "apps.category",
        _ => "apps.subdomains",
    };

    private static string DetailOf(AppMatcher app, Texts texts) => app.Kind switch
    {
        MatchKind.AppFolder => texts["apps.folder"],
        MatchKind.StorePackage => "Microsoft Store",
        MatchKind.Snap => "Snap",
        MatchKind.MacBundle => "",
        _ => AppPlace.LastOf(app.Value),
    };

    /// <param name="name">Of the program or the website.</param>
    /// <param name="detail">Stands beside it.</param>
    /// <param name="way">What the rule says.</param>
    /// <param name="texts">The words.</param>
    public static RuleUi Line(string name, string detail, TrafficPath way, Texts texts) =>
        new(name, detail, way, $"{name}: {texts["apps.tor"]}", $"{name}: {texts["apps.direct"]}", $"{name}: {texts["apps.blocked"]}");
}
