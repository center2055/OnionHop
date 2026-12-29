using Avalonia.Headless.XUnit;
using OnionHop.App.Apps;
using OnionHop.App.Tests.Bridges;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Apps;

/// <summary>The page Apps as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class AppsPicturesTests
{
    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "none", "en", Colours.Dark, 100, 1000, 680 },
        { "none", "de", Colours.Light, 150, 1000, 680 },
        { "five", "en", Colours.Dark, 100, 1000, 680 },
        { "five", "de", Colours.Light, 100, 1000, 680 },
        { "five", "fa", Colours.Dark, 100, 1000, 680 },
        { "five", "de", Colours.Dark, 150, 760, 1300 },
        { "five", "en", Colours.Light, 100, 760, 560 },
        { "five", "en", Colours.Light, 150, 1500, 1020 },
        { "chosen", "en", Colours.Dark, 100, 1000, 680 },
        { "chosen", "de", Colours.Light, 150, 760, 1300 },
        { "many", "en", Colours.Dark, 100, 1000, 680 },
        { "many", "de", Colours.Light, 150, 760, 1300 },
        { "warnings", "en", Colours.Dark, 100, 1000, 680 },
        { "warnings", "de", Colours.Light, 150, 760, 1300 },
        { "browser", "en", Colours.Dark, 100, 1000, 680 },
        { "browser", "de", Colours.Light, 100, 760, 560 },
        { "computer", "en", Colours.Light, 100, 1000, 860 },
        { "computer", "de", Colours.Dark, 100, 1000, 860 },
        { "add", "en", Colours.Dark, 100, 1000, 680 },
        { "add", "de", Colours.Light, 150, 760, 1300 },
        { "add by name", "en", Colours.Light, 100, 1000, 680 },
        { "sites", "en", Colours.Dark, 100, 1000, 680 },
        { "sites", "de", Colours.Light, 150, 760, 1300 },
        { "sites", "fa", Colours.Dark, 100, 1000, 680 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string state, string language, Colours theme, int textSize, int width, int height)
    {
        var start = Stage.Settings(language, theme, textSize);
        var settings = state switch
        {
            "none" => start.In(CoverageMode.Apps),
            "many" => start.In(CoverageMode.Apps, AppSamples.Many(200)),
            "browser" => start.In(CoverageMode.Browser, AppSamples.Five),
            "computer" => start.In(CoverageMode.Computer, AppSamples.Five[2..]).With(SettingsRegistry.Sites, AppSamples.Sites).With(SettingsRegistry.MyCountryDirect, true).With(SettingsRegistry.BridgeCountry, "DE"),
            "warnings" => start.In(CoverageMode.Apps, AppSamples.Five.Insert(0, new AppRule(new AppMatcher(MatchKind.Name, "firefox.exe"), TrafficPath.Direct))),
            _ => start.In(CoverageMode.Apps, AppSamples.Five).With(SettingsRegistry.Sites, AppSamples.Sites),
        };
        await using var bench = await AppSamples.OpenAsync(settings);
        if (state == "computer") bench.Outside.Apps.There = [.. bench.Outside.Apps.There, AppSamples.TorBrowser];
        if (state == "warnings")
        {
            bench.Outside.Apps.There = [AppSamples.Firefox, AppSamples.Steam, AppSamples.WebView, AppSamples.Telegram with { PagesBy = AppSamples.WebView.Matcher }];
            bench.Outside.Apps.Missing = [AppSamples.Five[4].App];
        }

        bench.HasLists(["geoip-de", "geoip-at", .. state is "sites" or "computer" ? (string[])[] : ["geosite-category-ads-all"]]);
        bench.Show(width, height);
        if (state is "five" or "chosen" or "many" or "computer" or "warnings") bench.Tell(AppSamples.Connected(settings));
        Prepare(bench.Page(), state);
        StoredPicture.Compare($"apps-{state.Replace(' ', '-')}-{language}-{theme}-{textSize}-{width}".ToLowerInvariant(), bench.Picture());
    }

    private static void Prepare(AppsViewModel page, string state)
    {
        switch (state)
        {
            case "chosen": page.Chosen = page.Rows[0]; break;
            case "sites": page.OpenSitesCommand.Execute(null); break;
            case "add" or "add by name":
                page.DoCommand.Execute(page.Ui.Foot.Buttons.Single(button => button.Action == AppsAction.Add));
                if (state == "add by name") ((AddBox)page.Sheet!).Search = "my game";
                break;
        }
    }
}
