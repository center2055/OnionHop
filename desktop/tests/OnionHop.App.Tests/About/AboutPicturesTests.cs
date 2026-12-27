using Avalonia.Headless.XUnit;
using OnionHop.App.About;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Connecting;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.About;

/// <summary>The page About as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class AboutPicturesTests
{
    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "page", "en", Colours.Dark, 100, 1000, 680 },
        { "page", "de", Colours.Light, 100, 1000, 680 },
        { "page", "fa", Colours.Light, 100, 1000, 680 },
        { "page", "de", Colours.Dark, 150, 1500, 1020 },
        { "page", "en", Colours.Light, 100, 520, 900 },
        { "page", "fa", Colours.Dark, 150, 760, 1300 },
        { "off", "en", Colours.Light, 100, 1000, 680 },
        { "ask", "de", Colours.Dark, 150, 1000, 1020 },
        { "newer", "en", Colours.Dark, 100, 1000, 680 },
        { "news", "en", Colours.Dark, 100, 1000, 680 },
        { "news", "de", Colours.Light, 150, 1000, 1020 },
        { "licences", "en", Colours.Light, 100, 1000, 680 },
        { "licences", "fa", Colours.Dark, 100, 1000, 680 },
        { "licences", "de", Colours.Light, 100, 520, 900 },
        { "licence", "en", Colours.Dark, 100, 1000, 680 },
        { "licence", "fa", Colours.Light, 150, 760, 1300 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string state, string language, Colours theme, int textSize, int width, int height)
    {
        await using var bench = await AboutPageTests.ShowAsync(Stage.Settings(language, theme, textSize), width, height);
        bench.Window.HasOwnBar = true;
        bench.Tell(state is "off" or "ask" ? Snapshot.Off : Homes.Connected());
        bench.Outside.Answer = _ => "https://github.com/center2055/OnionHop/releases/tag/v4.0.1";
        var page = AboutPageTests.Page(bench);
        if (state is "ask" or "newer") await page.CheckCommand.ExecuteAsync(null);
        if (state == "news") page.OpenNewsCommand.Execute(null);
        if (state == "licences") page.Sheet = page.LicencesFor("win-x64");
        if (state == "licence") page.OpenLicenceCommand.Execute(BuiltIn.OnionHop);

        StoredPicture.Compare($"page-about-{state}-{language}-{theme}-{textSize}-{width}".ToLowerInvariant(), bench.Picture());
    }
}
