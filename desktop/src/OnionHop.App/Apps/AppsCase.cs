using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Sites;
using OnionHop.Tunnel;

namespace OnionHop.App.Apps;

/// <summary>From when on the rules that the page shows decide something.</summary>
internal enum RulesCount
{
    FromNextConnect,

    /// <summary>A connection is on its way.</summary>
    Soon,

    Now,

    /// <summary>The connection is taking over a change.</summary>
    AfterChange,

    /// <summary>It goes on with those from before.</summary>
    Refused,

    /// <summary>It has no tunnel, because the user wanted only the browser this time.</summary>
    NotInThisConnection,

    /// <summary>The tunnel is being started again.</summary>
    WhenTunnelIsBack,

    NotCertain,
}

/// <summary>Everything that decides what the page says.</summary>
/// <param name="Home">The state, as Home sees it. No page has a view of its own on it.</param>
/// <param name="Seen">The programs that are known on this computer.</param>
/// <param name="IsChanging">The connection has not taken over the last change yet.</param>
/// <param name="Chosen">The rule of the line that is chosen.</param>
/// <param name="Said">What has just been done.</param>
/// <param name="CanUndo">It can be taken back.</param>
/// <param name="StateOf">Of a public list.</param>
internal sealed record AppsCase(HomeCase Home, ImmutableArray<AppEntry> Seen, bool IsChanging, AppRule? Chosen, string? Said, bool CanUndo, Func<string, SiteListState> StateOf)
{
    public AppSettings Settings => Home.Settings;

    public CoverageMode Mode => Settings.Get(SettingsRegistry.Coverage);

    /// <summary>Without a tunnel nobody sees which program a connection comes from.</summary>
    public bool HasRules => Mode != CoverageMode.Browser;

    public ImmutableArray<AppRule> Apps => Settings.Get(SettingsRegistry.Apps);

    public ImmutableArray<SiteRule> Sites => Settings.Get(SettingsRegistry.Sites);

    public bool IsRunning => Home.State is not (ConnectionState.Off or ConnectionState.Failed or ConnectionState.Disconnecting);

    public RulesCount Count => this switch
    {
        { IsRunning: false } => RulesCount.FromNextConnect,
        { Home.Facts.NotTaken: not null } => RulesCount.Refused,
        { IsChanging: true } => RulesCount.AfterChange,
        { HasRules: true, Home.Now.Coverage: Coverage.Browser or Coverage.PortOnly } => RulesCount.NotInThisConnection,
        { Home.IsTunnelAway: true } => RulesCount.WhenTunnelIsBack,
        { Home.IsUnsure: true } => RulesCount.NotCertain,
        { Home.Now.Tunnel: TunnelCarrying.Yes } => HasTheseRules ? RulesCount.Now : RulesCount.AfterChange,
        _ => RulesCount.Soon,
    };

    /// <summary>What is set to Tor is protected at this moment.</summary>
    public bool IsLive => Home.IsOn && !Home.IsUnsure && (HasRules ? Count == RulesCount.Now : Home.Covered == Covered.Browser && !IsChanging);

    /// <summary>What has no rule.</summary>
    public TrafficPath RestWay => (Mode, Home.IsTorOnly) switch
    {
        (CoverageMode.Computer, _) or (CoverageMode.Apps, true) => TrafficPath.Tor,

        // The Windows firewall lets out only Tor, and nothing leads the others there.
        (_, true) => TrafficPath.Blocked,
        _ => TrafficPath.Direct,
    };

    /// <summary>The first program that brings a Tor of its own and would go through ours with it. Null: there is none.</summary>
    public AppEntry? TorInsideTor => HasRules ? Seen.FirstOrDefault(entry => entry.HasOwnTor && (Apps.RuleFor(entry)?.Path ?? RestWay) == TrafficPath.Tor) : null;

    /// <summary>
    /// The first program with a rule that does not count for its pages, because another program loads those and goes another way.
    /// Null: there is none, or none that runs.
    /// </summary>
    public AppEntry? PagesElsewhere => HasRules
        ? Seen.FirstOrDefault(entry => entry.PagesBy is not null && Apps.RuleFor(entry) is { } rule && rule.Path != (RuleOfPages(entry)?.Path ?? RestWay))
        : null;

    /// <summary>Rules for websites that do nothing, because their list is not here.</summary>
    public int SitesWithoutList => Sites.Count(site => SiteList.NameFor(site.Kind, site.Value) is { } name && StateOf(name) != SiteListState.Here);

    /// <summary>In Tor-only mode the connection leaves out what goes directly, so its rules are others than those that were asked for.</summary>
    private bool HasTheseRules => Home.Now.TorOnly != TorOnlyState.Off || Home.Now.Coverage switch
    {
        Coverage.SomeApps some => Mode == CoverageMode.Apps && some.Apps.ToHashSet().SetEquals(Apps),
        Coverage.WholeComputer computer => Mode == CoverageMode.Computer && computer.Apps.ToHashSet().SetEquals(Apps),
        _ => false,
    };

    /// <summary>
    /// The one program with the name that this rule looks for. Null: it is not known yet, or there are several. Tor Browser
    /// also calls its file firefox.exe, and nobody who has chosen Firefox means that one.
    /// </summary>
    public AppEntry? OnlyOneFor(AppMatcher app) => Seen.Where(entry => !entry.HasOwnTor && app.Kind == MatchKind.Name && RuleLists.IsFor(app, entry)).DistinctBy(entry => entry.Matcher).ToList() is [var one] ? one : null;

    /// <summary>The rule for this program itself. One for a folder around it, such as that of a game shop, is for something else.</summary>
    public AppRule? OwnRuleOf(AppEntry entry) => Apps.Where(rule => rule.App.Kind != MatchKind.AppFolder || RuleLists.IsSame(rule.App, entry.Matcher)).ToImmutableArray().RuleFor(entry);

    /// <summary>For the program that loads the pages of this one.</summary>
    public AppRule? RuleOfPages(AppEntry entry) => Apps.RuleFor(Seen.FirstOrDefault(other => other.Matcher == entry.PagesBy) ?? new AppEntry("", null, entry.PagesBy!));

    /// <summary>A line for a program with this place can get a rule, or has one that can be changed.</summary>
    public bool CanSet(AppMatcher app) => Settings.HasRoomForRule() || Apps.Any(rule => RuleLists.IsSame(rule.App, app));

    /// <summary>
    /// The rule that decides instead of this one, for every program that this one is known to be for. Null: this one decides,
    /// or both say the same.
    /// </summary>
    public static AppMatcher? DecidedBy(AppRule rule, ImmutableArray<AppRule> rules, ImmutableArray<AppEntry> seen)
    {
        AppRule[] deciding = [.. seen.Where(entry => RuleLists.IsFor(rule.App, entry)).Select(entry => rules.RuleFor(entry)!)];
        return deciding is [var first, ..] && deciding.All(other => other.Path != rule.Path) ? first.App : null;
    }
}
