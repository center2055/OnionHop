using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;
using OnionHop.Tunnel.SingBox;

namespace OnionHop.Tests.Settings;

public class RuleListsTests
{
    private static readonly AppMatcher ByName = new(MatchKind.Name, "firefox.exe"), InFolder = new(MatchKind.AppFolder, @"C:\Program Files\Mozilla Firefox");

    [Fact]
    public void A_new_program_comes_to_the_top_and_a_known_one_only_changes_its_way()
    {
        var settings = Empty.WithRule(Tor(ByName)).WithRule(Tor(new(MatchKind.Name, "mail.exe"))).WithRule(new AppRule(new(MatchKind.Name, "FIREFOX.exe"), TrafficPath.Blocked));

        Assert.Equal("tor name:mail.exe\nblocked name:firefox.exe", settings.TextOf(SettingsRegistry.Apps));
        Assert.Equal("tor name:mail.exe", settings.WithoutRule(ByName).TextOf(SettingsRegistry.Apps));
    }

    [Fact]
    public void A_program_that_was_known_by_its_name_can_be_known_by_its_place()
    {
        var settings = Empty.WithRule(new AppRule(ByName, TrafficPath.Blocked)).WithRule(Tor(new(MatchKind.Name, "mail.exe")));
        Assert.Equal($"tor name:mail.exe\nblocked folder:{InFolder.Value}", settings.WithRuleFor(ByName, InFolder).TextOf(SettingsRegistry.Apps));

        // The more exact rule has counted all the time, so it stays as it is.
        var both = settings.WithRule(new AppRule(InFolder, TrafficPath.Direct)).WithRuleFor(ByName, InFolder);
        Assert.Equal($"direct folder:{InFolder.Value}\ntor name:mail.exe", both.TextOf(SettingsRegistry.Apps));
        Assert.Equal(both, both.WithRuleFor(ByName, InFolder));
    }

    /// <summary>With one rule too many the tunnel would not start at all.</summary>
    [Fact]
    public void There_is_never_a_rule_more_than_the_tunnel_takes()
    {
        var settings = Enumerable.Range(1, PlanCheck.MaxEntries - 1).Aggregate(Empty, (now, number) => now.WithRule(Tor(new(MatchKind.Name, $"app{number}.exe"))));
        Assert.True(settings.HasRoomForRule());
        Assert.False(settings.With(SettingsRegistry.MyCountryDirect, true).HasRoomForRule());

        var full = settings.WithRule(new SiteRule(SiteKind.Domain, "one.example", TrafficPath.Direct));
        Assert.False(full.HasRoomForRule());
        Assert.Equal(full, full.WithRule(new SiteRule(SiteKind.Domain, "two.example", TrafficPath.Direct)));
        Assert.Equal(full, full.WithRule(Tor(ByName)));

        // What is there can still be changed.
        Assert.Equal("blocked domain:one.example", full.WithRule(new SiteRule(SiteKind.Domain, "one.example", TrafficPath.Blocked)).TextOf(SettingsRegistry.Sites));
    }

    [Theory]
    [InlineData("example.com", SiteKind.Domain, "direct domain:example.com")]
    [InlineData(" https://Example.com/a/page?x=1 ", SiteKind.Domain, "direct domain:example.com")]
    [InlineData("*.example.com", SiteKind.Domain, "direct domain:example.com")]
    [InlineData("müller.example", SiteKind.Domain, "direct domain:xn--mller-kva.example")]
    [InlineData("192.0.2.0/24", SiteKind.Domain, "direct range:192.0.2.0/24")]
    [InlineData("2001:db8::/32", SiteKind.Domain, "direct range:2001:db8::/32")]
    [InlineData("DE", SiteKind.Country, "direct country:de")]
    [InlineData("category-ads-all", SiteKind.Category, "direct category:category-ads-all")]
    [InlineData("not a website", SiteKind.Domain, null)]
    [InlineData("192.0.2.0/99", SiteKind.Domain, null)]
    [InlineData("../passwd", SiteKind.Category, null)]
    [InlineData("", SiteKind.Domain, null)]
    public void A_website_is_understood_as_people_write_it(string typed, SiteKind kind, string? expected) =>
        Assert.Equal(expected, RuleLists.ReadSite(typed, kind, TrafficPath.Direct) is { } rule ? Empty.WithRule(rule).TextOf(SettingsRegistry.Sites) : null);

    /// <summary>What the page says about a program would else be another way than the one that its traffic takes.</summary>
    [Theory]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", "tor folder:C:\\Program Files\\Mozilla Firefox", "direct name:Firefox.exe", "direct name:firefox.exe")]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", "tor folder:C:\\Program Files\\Mozilla Firefox", "direct name:firefox", "direct name:firefox")]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", "blocked folder:C:\\Program Files\\Mozilla Firefox", "tor name:firefox.exe", "blocked folder:C:\\Program Files\\Mozilla Firefox")]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", "direct name:firefox.exe", "tor path:c:\\program files\\mozilla firefox\\firefox.exe", "tor path:c:\\program files\\mozilla firefox\\firefox.exe")]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\Game\game.exe", "tor folder:C:\\Program Files (x86)\\Steam", "direct folder:C:\\Program Files (x86)\\Steam\\steamapps\\common\\Game", "direct folder:C:\\Program Files (x86)\\Steam\\steamapps\\common\\Game")]
    [InlineData(@"C:\Program Files\Mozilla Firefox ESR\firefox.exe", "tor folder:C:\\Program Files\\Mozilla Firefox", "direct name:firefox.exe.exe", null)]
    [InlineData("/usr/bin/telegram-desktop", "tor name:telegram-deskto", "direct name:telegram", "tor name:telegram-deskto")]
    [InlineData("/opt/chat/telegram-desk", "tor name:telegram-deskto", "direct folder:/opt/cha", null)]
    public void Of_several_rules_for_one_program_the_same_one_decides_as_in_the_tunnel(string program, string one, string other, string? decides)
    {
        ImmutableArray<AppRule> rules = [Read(one), Read(other)];
        var system = program[0] == '/' ? TunnelSystem.Linux : TunnelSystem.Windows;
        var tunnel = new AppRules([.. rules.Select(rule => new AppRoute(rule.App, rule.Path, null))], TunnelCases.Environment(system));
        var expected = decides is null ? null : Read(decides);

        Assert.Equal(expected, rules.RuleFor(new AppEntry("Program", program, new AppMatcher(MatchKind.ExactPath, program))));
        Assert.Equal(expected?.Path, tunnel.WayOf(program));
    }

    private static AppRule Read(string rule) => RuleForms.App.TryRead(rule, out var read) ? read : throw new ArgumentException(rule);

    private static AppSettings Empty => AppSettings.New(SystemKind.Windows);

    private static AppRule Tor(AppMatcher app) => new(app, TrafficPath.Tor);
}
