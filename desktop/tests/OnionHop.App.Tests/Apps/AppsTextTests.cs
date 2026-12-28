using System.Collections.Immutable;
using OnionHop.App.Apps;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Sites;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Apps;

/// <summary>What the page says must be true in every state, so each sentence has a test of when it stands there and when not.</summary>
public sealed class AppsTextTests
{
    private static readonly AppSettings Some = Stage.Settings().In(CoverageMode.Apps, AppSamples.Five);

    [Theory]
    [InlineData("en", "Apps with Direct and all other apps connect directly", "see your own address")]
    [InlineData("de", "Apps mit Direkt und alle anderen verbinden sich direkt", "sehen deine eigene Adresse")]
    public void The_sentence_about_some_apps_names_both_sides_3_8(string language, string rest, string address)
    {
        var sides = Show(Some, language: language).Sides;

        Assert.Contains("Tor", sides, StringComparison.Ordinal);
        Assert.Contains(rest, sides, StringComparison.Ordinal);
        Assert.Contains(address, sides, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(CoverageMode.Apps, TrafficPath.Direct)]
    [InlineData(CoverageMode.Computer, TrafficPath.Tor)]
    [InlineData(CoverageMode.Browser, TrafficPath.Direct)]
    public void The_last_line_says_where_everything_without_a_rule_goes(CoverageMode mode, TrafficPath way) => Assert.Equal(("All other apps", way), LastOf(Show(Some.In(mode, AppSamples.Five))));

    [Fact]
    public void With_the_browser_alone_the_page_says_that_the_rules_have_no_effect()
    {
        var page = Show(Some.In(CoverageMode.Browser, AppSamples.Five), Homes.Connected(new Coverage.Browser()) with { SystemProxyOn = true });

        Assert.False(page.HasRules);
        Assert.Equal(["Your browser", "All other apps"], page.Others.Select(line => line.Name));
        Assert.Equal("The rules for apps and websites have no effect in this mode.", page.Sides);
        Assert.Equal(("", "", true), (page.Force, page.Limits, page.IsLive));
        Assert.Empty(page.Foot.Buttons);
        Assert.Empty(page.Notices);
    }

    [Fact]
    public void Without_a_proxy_of_the_system_no_browser_is_named()
    {
        var facts = Homes.Facts with { HasSystemProxy = false };

        Assert.Equal("Apps you set up yourself", Show(Some.In(CoverageMode.Browser), facts: facts).Others[0].Name);
    }

    public static TheoryData<string, string, bool> Moments => new()
    {
        { "off", "These rules count from the next connect on.", false },
        { "connecting", "These rules count as soon as the connection stands.", false },
        { "connected", "These rules count now. Restart apps that were open before.", true },
        { "changing", "The connection takes over the change in a moment. Until then the old rules count.", false },
        { "with other rules", "The connection takes over the change in a moment. Until then the old rules count.", false },
        { "failed", "These rules count from the next connect on.", false },
    };

    [Theory]
    [MemberData(nameof(Moments))]
    public void The_page_says_from_when_on_the_rules_count(string moment, string force, bool isLive)
    {
        var now = moment switch
        {
            "off" => Snapshot.Off,
            "connecting" => Snapshots.Connecting with { Coverage = new Coverage.SomeApps(AppSamples.Five) },
            "failed" => Snapshots.Failed,
            "with other rules" => AppSamples.Connected(Some.In(CoverageMode.Apps, AppSamples.Five[..2])),
            _ => AppSamples.Connected(Some),
        };
        var page = Show(Some, now, isChanging: moment == "changing");

        Assert.Equal((force, isLive), (page.Force, page.IsLive));
        Assert.Empty(page.Notices);
    }

    [Fact]
    public void Rules_in_another_order_are_the_same_rules() =>
        Assert.True(Show(Some.In(CoverageMode.Apps, [.. AppSamples.Five.Reverse()]), AppSamples.Connected(Some)).IsLive);

    [Fact]
    public void A_connection_only_for_the_browser_says_that_the_rules_do_not_count_in_it()
    {
        var page = Show(Some, Homes.Connected(new Coverage.Browser()) with { SystemProxyOn = true });

        Assert.Equal(["This connection only covers your browser, so these rules do not count in it."], page.Notices.Select(notice => notice.Text));
        Assert.Equal(("", false), (page.Force, page.IsLive));
    }

    [Theory]
    [InlineData(TunnelCarrying.No, "The tunnel is being started again. These rules count as soon as it stands.")]
    [InlineData(TunnelCarrying.NotSure, "It is not certain right now that these rules count. The page Home says more.")]
    public void Without_a_tunnel_that_surely_carries_nothing_is_called_in_force(TunnelCarrying tunnel, string says)
    {
        var page = Show(Some, AppSamples.Connected(Some) with { Tunnel = tunnel });

        Assert.Equal([says], page.Notices.Select(notice => notice.Text));
        Assert.Equal(("", false), (page.Force, page.IsLive));
    }

    [Fact]
    public void A_change_that_the_connection_refuses_is_not_called_in_force()
    {
        var page = Show(Some, AppSamples.Connected(Some), Homes.Facts with { NotTaken = ReasonCode.HelperTooSlow });

        Assert.Single(page.Notices);
        Assert.Equal(("", false), (page.Force, page.IsLive));
    }

    [Fact]
    public void With_Tor_only_mode_the_page_says_that_direct_does_not_count()
    {
        var some = Show(Some, AppSamples.Connected(Some) with { TorOnly = TorOnlyState.On, Coverage = new Coverage.SomeApps(AppSamples.Five[..2]) });
        Assert.Equal("Tor-only mode is on: everything goes through Tor, and Direct does not count.", some.Sides);
        Assert.Equal(("All other apps", TrafficPath.Tor), LastOf(some));

        var browser = Show(Some.In(CoverageMode.Browser), Homes.Connected(new Coverage.Browser()) with { SystemProxyOn = true, TorOnly = TorOnlyState.On });
        Assert.StartsWith("Tor-only mode is on: only what uses Tor reaches the internet.", browser.Sides, StringComparison.Ordinal);
        Assert.Equal(("All other apps", TrafficPath.Blocked), LastOf(browser));
    }

    [Theory]
    [InlineData(CoverageMode.Apps, true)]
    [InlineData(CoverageMode.Computer, false)]
    [InlineData(CoverageMode.Browser, false)]
    public void Only_with_some_apps_the_page_speaks_of_WSL_virtual_machines_containers_and_a_ping(CoverageMode mode, bool says)
    {
        var limits = Show(Some.In(mode, AppSamples.Five)).Limits;

        Assert.All(["WSL", "virtual machines", "containers", "ping"], word => Assert.Equal(says, limits.Contains(word, StringComparison.Ordinal)));
    }

    [Fact]
    public void Some_apps_without_one_that_uses_Tor_is_said_at_once()
    {
        Assert.Contains("No app uses Tor yet, so all of them connect directly.", Show(Some.In(CoverageMode.Apps, AppSamples.Five[2..])).Notices.Select(notice => notice.Text));
        Assert.DoesNotContain(Show(Some.In(CoverageMode.Computer, AppSamples.Five[2..])).Notices, notice => notice.Text.StartsWith("No app", StringComparison.Ordinal));
    }

    [Fact]
    public void Tor_Browser_through_the_tunnel_is_said_with_a_button_that_helps()
    {
        var notice = Assert.Single(Show(Some.In(CoverageMode.Computer), seen: [AppSamples.TorBrowser]).Notices);
        Assert.Equal("Tor Browser brings its own Tor. Through a second one it gets slower, not safer.", notice.Text);
        Assert.Equal((AppsAction.SetDirect, AppSamples.TorBrowser.Matcher), (notice.Button!.Action, notice.Button.App));

        Assert.Empty(Show(Some.In(CoverageMode.Computer, new AppRule(AppSamples.TorBrowser.Matcher, TrafficPath.Direct)), seen: [AppSamples.TorBrowser]).Notices);
        Assert.Empty(Show(Some, seen: [AppSamples.TorBrowser]).Notices);
    }

    [Fact]
    public void A_rule_for_the_name_firefox_exe_also_catches_Tor_Browser_and_the_page_says_so()
    {
        var settings = Some.In(CoverageMode.Apps, new AppRule(new AppMatcher(MatchKind.Name, "Firefox.exe"), TrafficPath.Tor));
        var notice = Assert.Single(Show(settings, seen: [AppSamples.TorBrowser, AppSamples.Firefox]).Notices);

        // Another rule would not help, because the tunnel takes the one with the name first.
        Assert.Contains("the rule for Firefox.exe counts for it too", notice.Text, StringComparison.Ordinal);
        Assert.Null(notice.Button);
    }

    [Fact]
    public void A_missing_list_is_said_and_stops_nothing_68()
    {
        var settings = Some.With(SettingsRegistry.Sites, AppSamples.Sites);

        Assert.Contains("2 rules for websites do nothing yet, because their lists are missing.", Show(settings, stateOf: _ => SiteListState.NotYet).Notices.Select(notice => notice.Text));
        Assert.Contains("1 rule for websites does nothing yet, because its list is missing.", Show(settings, stateOf: name => name == "geoip-at" ? SiteListState.Here : SiteListState.NotYet).Notices.Select(notice => notice.Text));
        Assert.Empty(Show(settings).Notices);
    }

    [Theory]
    [InlineData(null, SiteListState.Here, "Without your country this does nothing. Choose it first.")]
    [InlineData("DE", SiteListState.NotYet, "This list is missing, so the rule does nothing yet. It comes through Tor and counts from the connect after that.")]
    [InlineData("DE", SiteListState.Here, null)]
    public void The_switch_for_the_own_country_says_why_it_does_nothing(string? country, SiteListState state, string? why)
    {
        var settings = Some.With(SettingsRegistry.MyCountryDirect, true).With(SettingsRegistry.BridgeCountry, country);

        Assert.Equal(why, Show(settings, stateOf: _ => state).Country.Problem);
        Assert.Null(Show(settings.With(SettingsRegistry.MyCountryDirect, false), stateOf: _ => state).Country.Problem);
    }

    [Fact]
    public void The_own_country_says_when_there_is_no_room_left_for_it()
    {
        var full = Some.In(CoverageMode.Apps, AppSamples.Many(PlanCheck.MaxEntries)).With(SettingsRegistry.MyCountryDirect, true).With(SettingsRegistry.BridgeCountry, "DE");

        Assert.Equal("There is no room left among the rules, so this does nothing.", Show(full).Country.Problem);
    }

    [Fact]
    public void A_list_that_the_connection_goes_without_is_said_to_count_from_the_next_connect_on()
    {
        var rule = AppSamples.Sites[2];

        Assert.Null(RuleNames.Of(rule, _ => SiteListState.Here, [], Texts("en")).Problem);
        Assert.Equal("Left out: this list was missing or broken. The rule counts from the next connect on.", RuleNames.Of(rule, _ => SiteListState.Here, ["geoip-at"], Texts("en")).Problem);
        Assert.Equal("There is no public list with this name, so the rule does nothing.", RuleNames.Of(rule, _ => SiteListState.DoesNotExist, ["geoip-at"], Texts("en")).Problem);
    }

    [Fact]
    public void A_new_route_is_offered_only_where_there_is_one()
    {
        var (tor, direct) = (AppSamples.Five[0], AppSamples.Five[2]);

        Assert.Contains(AppsAction.NewRoute, Buttons(Show(Some, AppSamples.Connected(Some), chosen: tor)));
        Assert.DoesNotContain(AppsAction.NewRoute, Buttons(Show(Some, AppSamples.Connected(Some), chosen: direct)));
        Assert.DoesNotContain(AppsAction.NewRoute, Buttons(Show(Some, chosen: tor)));
        Assert.DoesNotContain(AppsAction.NewRoute, Buttons(Show(Some, AppSamples.Connected(Some), chosen: tor, isChanging: true)));
    }

    [Fact]
    public void A_rule_with_a_name_offers_the_place_of_the_program_once_one_was_seen()
    {
        var byName = AppSamples.Five[3];
        var game = AppSamples.Installed("Old Game", "Old Game", "Old Game.exe");

        Assert.DoesNotContain(AppsAction.UseItsPlace, Buttons(Show(Some, chosen: byName)));
        Assert.Contains(new AppsButton(AppsAction.UseItsPlace, "Only this program", @"C:\Program Files\Old Game\Old Game.exe"), Show(Some, chosen: byName, seen: [game]).Foot.Buttons);

        // With two of them nobody knows which one is meant.
        Assert.DoesNotContain(AppsAction.UseItsPlace, Buttons(Show(Some, chosen: byName, seen: [game, AppSamples.Installed("Old Game", "Copy", "old game.exe")])));
    }

    [Fact]
    public void Two_hundred_rules_leave_no_room_and_the_page_says_so()
    {
        var full = Show(Some.In(CoverageMode.Apps, AppSamples.Many(PlanCheck.MaxEntries))).Foot;

        Assert.Equal("There is room for 200 rules, and all of it is taken. Remove one first.", full.Text);
        Assert.Empty(full.Buttons);
    }

    private static (string Name, TrafficPath Way) LastOf(AppsUi page) => (page.Others[^1].Name, page.Others[^1].Way);

    private static IEnumerable<AppsAction> Buttons(AppsUi page) => page.Foot.Buttons.Select(button => button.Action);

    private static Texts Texts(string language) => OnionHop.App.Languages.Texts.Of(Language.All.First(known => known.Code == language));

    private static AppsUi Show(
        AppSettings settings,
        Snapshot? now = null,
        HomeFacts? facts = null,
        ImmutableArray<AppEntry>? seen = null,
        bool isChanging = false,
        AppRule? chosen = null,
        Func<string, SiteListState>? stateOf = null,
        string language = "en") =>
        AppsText.From(new AppsCase(new HomeCase(now ?? Snapshot.Off, settings, facts ?? Homes.Facts), seen ?? [], isChanging, chosen, null, false, stateOf ?? (_ => SiteListState.Here)), Texts(language));
}
