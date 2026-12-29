using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>Turns the rules and the state into what the page says.</summary>
internal static class AppsText
{
    public static AppsUi From(AppsCase page, Texts texts) => new(
        HomePicks.Mode(page.Home, texts),
        page.HasRules,
        [.. NoticesOf(page, texts)],
        [.. OthersIn(page, texts)],
        page.IsLive,
        FootOf(page, texts),
        SidesOf(page, texts),
        ForceOf(page, texts),
        page is { Mode: CoverageMode.Apps, RestWay: TrafficPath.Direct } ? texts["apps.limits"] : "",
        CountryOf(page, texts),
        texts.Count("apps.rules", page.Sites.Length));

    private static IEnumerable<AppsNotice> NoticesOf(AppsCase page, Texts texts)
    {
        var count = page.Count switch
        {
            RulesCount.Refused => texts.Say("home.notTaken", HomeText.WhyNotTaken(page.Home, page.Home.Facts.NotTaken!.Value, texts)),
            RulesCount.NotInThisConnection => texts["apps.notInThis"],
            RulesCount.WhenTunnelIsBack => texts["apps.tunnelAway"],
            RulesCount.NotCertain when page.HasRules => texts["apps.notCertain"],
            _ => null,
        };
        if (count is not null) yield return new AppsNotice(count);
        if (!page.HasRules) yield break;

        // Nobody would notice it before a website has seen their address.
        if (page is { Mode: CoverageMode.Apps, Apps.IsEmpty: false } && page.Apps.All(rule => rule.Path != TrafficPath.Tor)) yield return new AppsNotice(texts["apps.noneWithTor"]);
        if (page.SitesWithoutList is > 0 and var missing) yield return new AppsNotice(texts.Count("apps.listsMissing", missing));
        if (page.PagesElsewhere is { } app)
        {
            var name = RuleNames.Of(app.Matcher, page.Seen);
            yield return new AppsNotice(texts.Say("apps.pages", name), SetTo(page, page.RuleOfPages(app)?.App ?? app.PagesBy!, page.Apps.RuleFor(app)!.Path, texts["apps.pagesToo"]));
        }

        if (page.TorInsideTor is not { } twice) yield break;
        yield return page.Apps.RuleFor(twice) is { App.Kind: MatchKind.Name } byName
            ? new AppsNotice(texts.Say("apps.twiceByName", twice.Name, byName.App.Value))
            : new AppsNotice(texts.Say("apps.twice", twice.Name), SetTo(page, twice.Matcher, TrafficPath.Direct, texts["apps.setDirect"]));
    }

    private static AppsButton? SetTo(AppsCase page, AppMatcher app, TrafficPath way, string text) => page.CanSet(app) ? new AppsButton(AppsAction.SetRule, text, Rule: new AppRule(app, way)) : null;

    private static IEnumerable<RuleUi> OthersIn(AppsCase page, Texts texts)
    {
        if (!page.HasRules) yield return RuleNames.Line(texts[page.Home.Covered == Covered.Ports ? "apps.ports" : "apps.browser"], "", TrafficPath.Tor, texts) with { IsWebsite = page.Home.Covered != Covered.Ports };
        yield return RuleNames.Line(texts["apps.others"], "", page.RestWay, texts);
    }

    private static AppsFoot FootOf(AppsCase page, Texts texts)
    {
        if (!page.HasRules) return new AppsFoot("", texts["apps.otherModes"], []);
        var hasRoom = page.Settings.HasRoomForRule();
        AppsButton[] add = hasRoom ? [new(AppsAction.Add, texts["apps.add"])] : [];
        if (page.Chosen is not { } rule)
        {
            AppsButton[] undo = page.CanUndo ? [new(AppsAction.Undo, texts["common.undo"])] : [];
            var hint = !hasRoom ? texts.Say("apps.full", PlanCheck.MaxEntries) : texts[page.Apps.IsEmpty ? "apps.none" : "apps.choose"];
            return new AppsFoot("", page.Said ?? hint, [.. undo, .. add]);
        }

        AppsButton[] route = page.Count == RulesCount.Now && page.Home.IsOn && rule.Path == TrafficPath.Tor ? [new(AppsAction.NewRoute, texts["apps.newRoute"], texts["apps.newRouteTip"])] : [];
        AppsButton[] place = page.OnlyOneFor(rule.App) is { } seen ? [new(AppsAction.UseItsPlace, texts["apps.onlyThis"], seen.Program)] : [];
        return new AppsFoot(RuleNames.Of(rule.App, page.Seen), page.Said ?? AboutChosen(page, rule, texts), [.. route, .. place, new AppsButton(AppsAction.Remove, texts["apps.remove"]), .. add]);
    }

    private static string AboutChosen(AppsCase page, AppRule rule, Texts texts) => rule switch
    {
        _ when AppPlace.IsShared(rule.App) => texts["apps.shared"],
        { App.Kind: MatchKind.Name } => texts.Say("apps.byName", rule.App.Value),
        _ when page.Seen.Any(entry => entry.HasOwnTor && RuleLists.IsSame(entry.Matcher, rule.App)) => rule.Path == TrafficPath.Direct ? texts["apps.ownTor"] : "",
        { App.Kind: MatchKind.ExactPath } => texts.Say("apps.onlyFile", AppPlace.LastOf(rule.App.Value)),
        { App.Kind: MatchKind.StorePackage } => texts["apps.store"],
        { Path: TrafficPath.Tor } when page.IsLive => texts["apps.ownRoute"],
        { App.Kind: MatchKind.AppFolder } => texts["apps.wholeFolder"],
        _ => "",
    };

    private static string SidesOf(AppsCase page, Texts texts) => texts[(page.Mode, page.Home.IsTorOnly) switch
    {
        (CoverageMode.Browser, true) => "apps.torOnlyBrowser",
        (_, true) => "apps.torOnly",
        (CoverageMode.Apps, _) => "apps.sidesApps",
        (CoverageMode.Computer, _) => "apps.sidesComputer",
        _ => "apps.sidesBrowser",
    }];

    /// <summary>What is wrong stands above the list instead.</summary>
    private static string ForceOf(AppsCase page, Texts texts) => page switch
    {
        { Count: RulesCount.AfterChange } => texts["apps.changing"],
        { HasRules: false } => "",
        { Count: RulesCount.FromNextConnect } => texts["apps.fromNext"],
        { Count: RulesCount.Soon } => texts["apps.soon"],
        { Count: RulesCount.Now } => texts["apps.now"],
        _ => "",
    };

    private static CountryUi CountryOf(AppsCase page, Texts texts)
    {
        var country = page.Settings.Get(SettingsRegistry.BridgeCountry);
        var hint = country is null ? texts["apps.countryNone"] : texts.Say("apps.countryHint", texts.Language.CountryName(country));
        return new CountryUi(hint, page.Settings.Get(SettingsRegistry.MyCountryDirect) ? WhyNoCountry(page, country, texts) : null);
    }

    private static string? WhyNoCountry(AppsCase page, string? country, Texts texts)
    {
        if (country is null) return texts["apps.countryMissing"];
        if (page.Apps.Length + page.Sites.Length >= PlanCheck.MaxEntries) return texts["apps.countryNoRoom"];
        var list = SiteList.NameFor(SiteKind.Country, country)!;
        return RuleNames.ProblemOf(page.StateOf(list), page.Home.Now.ListsLeftOut.Contains(list), texts);
    }
}
