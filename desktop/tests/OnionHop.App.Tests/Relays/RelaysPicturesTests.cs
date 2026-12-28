using Avalonia.Headless.XUnit;
using OnionHop.App.Relays;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Relays;

/// <summary>The page Relays as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class RelaysPicturesTests
{
    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "relay", "en", Colours.Dark, 100, 1000, 680 },
        { "relay", "de", Colours.Light, 100, 1000, 680 },
        { "relay", "fa", Colours.Dark, 100, 1000, 680 },
        { "relay", "de", Colours.Dark, 150, 1500, 1020 },
        { "relay", "en", Colours.Light, 100, 760, 560 },
        { "relay", "fa", Colours.Light, 150, 760, 1300 },
        { "relay", "de", Colours.Light, 100, 520, 900 },
        { "empty", "en", Colours.Dark, 100, 1000, 680 },
        { "empty", "de", Colours.Light, 150, 1000, 680 },
        { "first", "en", Colours.Light, 100, 1000, 680 },
        { "search", "en", Colours.Dark, 100, 1000, 680 },
        { "nothing", "fa", Colours.Dark, 100, 1000, 680 },
        { "lost", "en", Colours.Dark, 100, 1000, 680 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string state, string language, Colours theme, int textSize, int width, int height)
    {
        await using var bench = await RelayWatchTests.OpenAsync(state == "empty" ? RelayList.None : RelayExamples.List, SettingsFor(state, Stage.Settings(language, theme, textSize)));
        if (state is "relay" or "first") bench.Connection.OnReadRelays = _ => Task.FromResult<RelayList?>(RelayExamples.List);
        if (state is "relay" or "first") bench.Tell(Homes.Connected(isDirect: true));

        bench.Window.HasOwnBar = true;
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Window.Model.Page = PageKind.Relays;
        var page = bench.Window.Model.Relays;
        if (state == "first") page.End = RelayEnd.First;
        if (state is "search" or "nothing") page.Search = state == "search" ? "lin" : "xyz";
        StoredPicture.Compare($"page-relays-{state}-{language}-{theme}-{textSize}-{width}".ToLowerInvariant(), bench.Picture());
    }

    private static AppSettings SettingsFor(string state, AppSettings settings) => state switch
    {
        "relay" => settings.With(SettingsRegistry.ExitRelay, RelayExamples.Kestrel.Fingerprint),
        "first" => settings.With(SettingsRegistry.EntryCountry, "DE"),
        "lost" => settings.With(SettingsRegistry.ExitRelay, new string('B', 40)),
        _ => settings,
    };
}
