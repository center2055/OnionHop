using System.Collections.Immutable;
using OnionHop.App.Apps;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Apps;

/// <summary>Programs of a computer that nobody has.</summary>
internal static class AppSamples
{
    public static AppEntry Firefox { get; } = Installed("Firefox", "Mozilla Firefox", "firefox.exe");

    public static AppEntry Steam { get; } = Installed("Steam", "Steam", "steam.exe");

    public static AppEntry TorBrowser { get; } = new("Tor Browser", @"C:\Tor Browser\Browser\firefox.exe", new AppMatcher(MatchKind.AppFolder, @"C:\Tor Browser\Browser"), HasOwnTor: true);

    public static AppEntry Telegram { get; } = new("Telegram", null, new AppMatcher(MatchKind.StorePackage, "TelegramMessenger.TelegramDesktop_8wekyb3d8bbwe"));

    /// <summary>Loads the pages of other apps.</summary>
    public static AppEntry WebView { get; } = Installed("Microsoft Edge WebView2", @"Microsoft\EdgeWebView", @"Application\159.0.4402.78\msedgewebview2.exe");

    /// <summary>As in the drawing: two with Tor, two past it, one that gets nothing.</summary>
    public static ImmutableArray<AppRule> Five { get; } =
    [
        new(Firefox.Matcher, TrafficPath.Tor),
        new(Telegram.Matcher, TrafficPath.Tor),
        new(Steam.Matcher, TrafficPath.Direct),
        new(new AppMatcher(MatchKind.Name, "old game.exe"), TrafficPath.Direct),
        new(new AppMatcher(MatchKind.ExactPath, @"D:\Tools\updater.exe"), TrafficPath.Blocked),
    ];

    public static ImmutableArray<SiteRule> Sites { get; } =
    [
        new(SiteKind.Domain, "bank.example", TrafficPath.Direct),
        new(SiteKind.AddressRange, "198.51.100.0/24", TrafficPath.Direct),
        new(SiteKind.Country, "at", TrafficPath.Direct),
        new(SiteKind.Category, "category-ads-all", TrafficPath.Blocked),
    ];

    /// <summary>Every fourth one goes directly.</summary>
    public static ImmutableArray<AppRule> Many(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new AppRule(new AppMatcher(MatchKind.ExactPath, $@"C:\Programs\Tool {i:000}\tool{i}.exe"), i % 4 == 0 ? TrafficPath.Direct : TrafficPath.Tor))];

    public static AppSettings In(this AppSettings settings, CoverageMode mode, params ImmutableArray<AppRule> rules) => settings.With(SettingsRegistry.Coverage, mode).With(SettingsRegistry.Apps, rules);

    /// <summary>A connection that has taken over these settings.</summary>
    public static Snapshot Connected(AppSettings settings) => Snapshots.Connected with
    {
        Tunnel = TunnelCarrying.Yes,
        Coverage = settings.Get(SettingsRegistry.Coverage) == CoverageMode.Apps ? new Coverage.SomeApps(settings.Get(SettingsRegistry.Apps)) : new Coverage.WholeComputer(settings.Get(SettingsRegistry.Apps)),
    };

    /// <summary>With the page open, and with the programs of this file on the computer.</summary>
    public static async Task<AppBench> OpenAsync(AppSettings? settings = null)
    {
        var bench = await AppBench.OpenAsync(settings ?? Stage.Settings().In(CoverageMode.Apps, Five));
        bench.Outside.Apps.There = [Firefox, Steam, Telegram, Installed("VLC media player", @"VideoLAN\VLC", "vlc.exe"), Installed("Signal", "Signal", "Signal.exe")];
        return bench;
    }

    public static AppsViewModel Page(this AppBench bench)
    {
        bench.Window.Model.Page = PageKind.Apps;
        bench.Settle();
        return bench.Window.Model.Apps;
    }

    /// <summary>As if the lists had come through Tor.</summary>
    public static void HasLists(this AppBench bench, params IEnumerable<string> names)
    {
        var folder = Directory.CreateDirectory(Path.Combine(bench.Outside.Parts.DataFolder, Contracts.Folders.SiteLists));
        foreach (var name in names) File.WriteAllBytes(Path.Combine(folder.FullName, $"{name}.srs"), [1]);
    }

    public static AppEntry Installed(string name, string folder, string file) =>
        new(name, $@"C:\Program Files\{folder}\{file}", new AppMatcher(MatchKind.AppFolder, $@"C:\Program Files\{folder}"));
}
