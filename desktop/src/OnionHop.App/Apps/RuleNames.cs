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

    /// <param name="rule">For a program.</param>
    /// <param name="rules">All of them, because another one can come first.</param>
    /// <param name="seen">What is known on this computer.</param>
    /// <param name="missing">What is not here now.</param>
    /// <param name="texts">The words.</param>
    public static RuleUi Of(AppRule rule, ImmutableArray<AppRule> rules, ImmutableArray<AppEntry> seen, ImmutableHashSet<AppMatcher> missing, Texts texts)
    {
        var (app, isPath) = (rule.App, rule.App.Kind is MatchKind.ExactPath or MatchKind.AppFolder);
        var problem = missing.Contains(app) ? texts["apps.missing"] : AppsCase.DecidedBy(rule, rules, seen) is { } first ? texts.Say("apps.otherFirst", FileOrName(first, seen)) : null;
        return Line(Of(app, seen), DetailOf(app, texts), rule.Path, texts) with { Place = isPath ? app.Value : null, Problem = problem };
    }

    /// <summary>Both lines can have the same name, and then only the file tells them apart.</summary>
    private static string FileOrName(AppMatcher app, ImmutableArray<AppEntry> seen) => app.Kind is MatchKind.Name or MatchKind.ExactPath ? AppPlace.LastOf(app.Value) : Of(app, seen);

    /// <param name="rule">For a website.</param>
    /// <param name="stateOf">Of the list that the rule needs.</param>
    /// <param name="leftOut">Lists that the connection goes without.</param>
    /// <param name="texts">The words.</param>
    public static RuleUi Of(SiteRule rule, Func<string, SiteListState> stateOf, ImmutableArray<string> leftOut, Texts texts)
    {
        var line = Line(NameOf(rule, texts), DetailOf(rule, texts), rule.Path, texts) with { IsWebsite = true };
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

    /// <summary>"facebook" alone is not "facebook.com" but an ending like ".com", and nobody means that.</summary>
    private static string DetailOf(SiteRule rule, Texts texts) =>
        rule.Kind == SiteKind.Domain && !rule.Value.Contains('.') ? texts.Say("apps.ending", rule.Value) : texts[KindKey(rule)];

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
