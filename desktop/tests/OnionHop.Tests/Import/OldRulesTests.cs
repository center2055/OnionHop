using System.Diagnostics;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Import;

public sealed class OldRulesTests
{
    private const string Tunnel = "TUN/VPN Mode (Admin)";

    [Theory]
    [InlineData("Proxy Mode (Recommended)", false, "browser")]
    [InlineData("Proxy Mode (Recommended)", true, "browser")]
    [InlineData(Tunnel, true, "apps")]
    [InlineData(Tunnel, false, "computer")]
    [InlineData(null, false, "browser")]
    public async Task The_mode_and_the_switch_become_one_choice(string? mode, bool isSplit, string expected)
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.12.2", ("SelectedConnectionMode", mode), ("UseHybridRouting", isSplit));

        Assert.Equal(expected, (await lab.RunAsync()).Settings.TextOf(SettingsRegistry.Coverage));
    }

    /// <summary>The cases of 3.13. A name with a blank was cut in two before (3.13).</summary>
    [Theory]
    [InlineData(SystemKind.Windows, "firefox.exe\nFirefox.exe\nFIREFOX.EXE", "firefox.exe")]
    [InlineData(SystemKind.Windows, "# mine\nFreeTube\nbrowser", "FreeTube.exe|browser.exe")]
    [InlineData(SystemKind.Windows, "C:\\Games\\steam.exe; mail.exe\tnotes.exe chat.exe", "steam.exe|mail.exe|notes.exe|chat.exe")]
    [InlineData(SystemKind.Windows, "\"C:\\Program Files\\Epic Games\\Epic Launcher.exe\"", "Epic Launcher.exe|Epic.exe|Launcher.exe")]
    [InlineData(SystemKind.Windows, "steam discord", "steam discord.exe|steam.exe|discord.exe")]
    [InlineData(SystemKind.MacOS, "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "Google Chrome|Google|Chrome")]
    [InlineData(SystemKind.Linux, "/usr/bin/steam /usr/bin/discord", "steam|discord")]
    [InlineData(SystemKind.Linux, null, "")]
    public void Programs_come_over_by_name(SystemKind system, string? text, string expected) => Assert.Equal(expected, string.Join('|', OldRules.Names(text, system)));

    /// <summary>A word of a name must never send another program around Tor (3.13).</summary>
    [Theory]
    [InlineData(SystemKind.Windows, "Docker Desktop.exe", "Docker Desktop.exe")]
    [InlineData(SystemKind.Windows, "Firefox Nightly", "Firefox Nightly.exe|Nightly.exe")]
    [InlineData(SystemKind.Windows, "Firefox.exe chrome.exe", "Firefox.exe|chrome.exe")]
    [InlineData(SystemKind.Windows, "steam discord", "steam discord.exe|steam.exe|discord.exe")]
    [InlineData(SystemKind.Linux, "Docker Desktop, Discord PTB", "Docker Desktop|Discord PTB")]
    public void Around_Tor_only_goes_what_was_meant(SystemKind system, string text, string expected) =>
        Assert.Equal(expected, string.Join('|', OldRules.Names(text, system, ["firefox.exe", "chrome.exe"])));

    /// <summary>It took half a minute when the search began again at each blank.</summary>
    [Fact]
    public void A_long_row_of_blanks_takes_no_time()
    {
        var watch = Stopwatch.StartNew();

        Assert.Contains("b.exe", OldRules.Names("a" + new string(' ', 200_000) + "b", SystemKind.Windows));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
    }

    [Fact]
    public async Task Browsers_get_lines_that_everybody_can_see_issue_92()
    {
        using var lab = new ImportLab { Installed = ["Brave.exe", "game.exe", "opera.exe", "librewolf.exe"] };
        lab.WithSettings("3.13", ("SelectedConnectionMode", Tunnel), ("UseHybridRouting", true), ("HybridTorApps", "mail.exe"), ("HybridBypassApps", "opera.exe, mail.exe, chrome.exe"));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(
            """
            tor name:firefox.exe
            tor name:msedge.exe
            tor name:Brave.exe
            tor name:librewolf.exe
            direct name:opera.exe
            direct name:mail.exe
            direct name:chrome.exe
            """.ReplaceLineEndings("\n"),
            settings.TextOf(SettingsRegistry.Apps));
        Assert.Equal(ImportReason.BrowsersHaveLines, Assert.Single(report.Rows, row => row.Name == "apps.rules").Reason);
    }

    [Theory]
    [InlineData(SystemKind.Linux, "firefox|chrome|chromium|brave")]
    [InlineData(SystemKind.MacOS, "Safari|Google Chrome|Firefox|Brave Browser|Microsoft Edge")]
    public async Task Without_all_web_traffic_only_the_old_browsers_come(SystemKind system, string expected)
    {
        using var lab = new ImportLab(system) { Installed = ["opera", "vivaldi"] };
        lab.WithSettings("3.13", ("SelectedConnectionMode", Tunnel), ("UseHybridRouting", true), ("HybridRouteAllWebTraffic", false));

        Assert.Equal(expected.Split('|'), (await lab.RunAsync()).Settings.Get(SettingsRegistry.Apps).Select(rule => rule.App.Value));
    }

    /// <summary>3.x ignored the list there. In V4 it counts for the whole computer too, so it would open a hole.</summary>
    [Fact]
    public async Task With_the_whole_computer_nothing_suddenly_goes_around_Tor()
    {
        using var lab = new ImportLab();
        lab.WithSettings("3.13", ("SelectedConnectionMode", Tunnel), ("HybridBypassApps", "steam.exe"), ("HybridTorApps", "mail.exe"));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal("tor name:mail.exe", settings.TextOf(SettingsRegistry.Apps));
        Assert.Contains(new ImportRow(ImportOutcome.Gone, "HybridBypassApps", ImportReason.DirectOnlyCountedForApps, "steam.exe"), report.Rows);
    }

    [Fact]
    public async Task Six_lists_of_sites_become_one_issue_55()
    {
        using var lab = new ImportLab();
        lab.WithSettings(
            "3.13",
            ("BypassRoutingRules", "https://Bank.example/login, .shop.example\n198.51.100.0/24\nboth.example\n192.0.2.7"),
            ("BlockRoutingRules", "# old\nboth.example"),
            ("BypassCountries", "DE,at"),
            ("BlockCountries", "XX\nnowhere"),
            ("BypassSiteCategories", "category-bank"),
            ("BlockSiteCategories", "Category-ADS"));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(
            """
            blocked domain:both.example
            blocked country:xx
            blocked category:category-ads
            direct domain:bank.example
            direct domain:shop.example
            direct range:198.51.100.0/24
            direct range:192.0.2.7
            direct country:de
            direct country:at
            direct category:category-bank
            """.ReplaceLineEndings("\n"),
            settings.TextOf(SettingsRegistry.Sites));
        Assert.Contains(new ImportRow(ImportOutcome.Unreadable, "sites.rules", Value: "blocked country:nowhere"), report.Rows);
    }

    [Fact]
    public async Task Too_many_rules_do_not_stop_every_connection()
    {
        using var lab = new ImportLab();
        lab.WithSettings(
            "3.13",
            ("HybridTorApps", string.Join('\n', Enumerable.Range(1, 150).Select(number => $"app{number}.exe"))),
            ("BypassRoutingRules", string.Join('\n', Enumerable.Range(1, 50).Select(number => $"direct{number}.example"))),
            ("BlockRoutingRules", "bad1.example\nbad2.example"));

        var (report, settings) = await lab.RunAsync();

        Assert.Equal(PlanCheck.MaxEntries, settings.Get(SettingsRegistry.Apps).Length + settings.Get(SettingsRegistry.Sites).Length);
        Assert.Contains(new ImportRow(ImportOutcome.Gone, "sites.rules", ImportReason.TooManyRules, "direct domain:direct49.example\ndirect domain:direct50.example"), report.Rows);
    }
}
