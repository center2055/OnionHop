using System.Collections.Immutable;
using System.Text;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Settings;

/// <summary>What a user does with the rules for programs and websites. Each step gives back other settings and never fails.</summary>
public static class RuleLists
{
    private const StringComparison AnyCase = StringComparison.OrdinalIgnoreCase;

    /// <summary>Linux keeps no more of a program's name, and lists of 3.x hold such names.</summary>
    private const int LongestLinuxName = 15;

    /// <summary>The tunnel takes no more rules, and with one too many there would be no connection at all.</summary>
    public static bool HasRoomForRule(this AppSettings settings) =>
        settings.Get(SettingsRegistry.Apps).Length + settings.Get(SettingsRegistry.Sites).Length + (settings.Get(SettingsRegistry.MyCountryDirect) ? 1 : 0) < PlanCheck.MaxEntries;

    /// <summary>A program that has a rule keeps its place and gets the new way. Another one comes to the top, if there is room.</summary>
    public static AppSettings WithRule(this AppSettings settings, AppRule rule)
    {
        var rules = settings.Get(SettingsRegistry.Apps);
        var place = rules.PlaceOf(rule.App);
        return place >= 0 ? settings.With(SettingsRegistry.Apps, rules.SetItem(place, rules[place] with { Path = rule.Path }))
            : settings.HasRoomForRule() ? settings.With(SettingsRegistry.Apps, rules.Insert(0, rule))
            : settings;
    }

    /// <summary>The rule that decides for this program, as in the tunnel. Null: there is none for it.</summary>
    public static AppRule? RuleFor(this ImmutableArray<AppRule> rules, AppEntry app) =>
        AppOrder.Sort(rules.Where(rule => IsFor(rule.App, app)), rule => rule.App, rule => rule.Path).FirstOrDefault();

    /// <summary>Whether a rule that finds its program so also finds this one.</summary>
    public static bool IsFor(AppMatcher rule, AppEntry app)
    {
        if (rule.Kind == app.Matcher.Kind && rule.Value.Equals(app.Matcher.Value, AnyCase)) return true;
        if (app.Program is not { } program) return false;
        return rule.Kind switch
        {
            MatchKind.ExactPath => program.Equals(rule.Value, AnyCase),
            MatchKind.Name when program[0] == '/' && Encoding.UTF8.GetByteCount(rule.Value) == LongestLinuxName => AppPlace.LastOf(program).StartsWith(rule.Value, AnyCase),
            MatchKind.Name => AppPlace.LastOf(program) is var file && (file.Equals(rule.Value, AnyCase) || file.Equals($"{rule.Value}.exe", AnyCase)),
            MatchKind.AppFolder or MatchKind.MacBundle => program.StartsWith(rule.Value, AnyCase) && program[rule.Value.TrimEnd('/', '\\').Length..] is ['/' or '\\', ..],
            _ => false,
        };
    }

    public static AppSettings WithoutRule(this AppSettings settings, AppMatcher app) =>
        settings.With(SettingsRegistry.Apps, settings.Get(SettingsRegistry.Apps).RemoveAll(rule => IsSame(rule.App, app)));

    /// <summary>The same way for the same program, found in another manner. A rule that finds it so already stays as it is.</summary>
    public static AppSettings WithRuleFor(this AppSettings settings, AppMatcher before, AppMatcher after)
    {
        var rules = settings.Get(SettingsRegistry.Apps);
        var place = rules.PlaceOf(before);
        if (place < 0 || IsSame(before, after)) return settings;
        return rules.PlaceOf(after) >= 0 ? settings.WithoutRule(before) : settings.With(SettingsRegistry.Apps, rules.SetItem(place, rules[place] with { App = after }));
    }

    /// <summary>As with programs: only a new one needs room.</summary>
    public static AppSettings WithRule(this AppSettings settings, SiteRule rule)
    {
        var rules = settings.Get(SettingsRegistry.Sites);
        var place = rules.PlaceOf(rule);
        return place >= 0 ? settings.With(SettingsRegistry.Sites, rules.SetItem(place, rule))
            : settings.HasRoomForRule() ? settings.With(SettingsRegistry.Sites, rules.Insert(0, rule))
            : settings;
    }

    public static AppSettings WithoutRule(this AppSettings settings, SiteRule site) =>
        settings.With(SettingsRegistry.Sites, settings.Get(SettingsRegistry.Sites).RemoveAll(rule => IsSame(rule, site)));

    /// <summary>What somebody has typed. People also copy a whole web address, or write "*." in front. Null: it is no website and no address.</summary>
    /// <param name="typed">With <see cref="SiteKind.Domain"/> it can also be an address or a range of them.</param>
    /// <param name="kind">What it is meant to be.</param>
    /// <param name="way">For the rule.</param>
    public static SiteRule? ReadSite(string typed, SiteKind kind, TrafficPath way)
    {
        var site = typed.Trim();
        var text = kind == SiteKind.Domain ? RuleForms.PlaceIn(site.TrimStart('*')) : $"{Forms.WordOf(kind)}:{site}";
        return RuleForms.Site.TryRead($"{Forms.WordOf(way)} {text}", out var rule) ? rule : null;
    }

    public static bool IsSame(AppMatcher one, AppMatcher other) => RuleForms.IdentityOf(one) == RuleForms.IdentityOf(other);

    /// <summary>The same website, whatever its way is.</summary>
    public static bool IsSame(SiteRule one, SiteRule other) => RuleForms.IdentityOf(one) == RuleForms.IdentityOf(other);

    private static int PlaceOf(this ImmutableArray<AppRule> rules, AppMatcher app) => rules.IndexOf(rules.FirstOrDefault(rule => IsSame(rule.App, app))!);

    private static int PlaceOf(this ImmutableArray<SiteRule> rules, SiteRule site) => rules.IndexOf(rules.FirstOrDefault(rule => IsSame(rule, site))!);
}
