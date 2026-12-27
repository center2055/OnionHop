using System.Globalization;
using Avalonia.Headless.XUnit;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Connecting;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Logs;

/// <summary>The page Logs as it looked when somebody has last put it beside the drawing. See <see cref="StoredPicturesTests"/>.</summary>
public sealed class LogsPicturesTests
{
    /// <summary>The lines of the drawing.</summary>
    private static readonly IReadOnlyList<string> Lines =
    [
        "14:02:11 Try 1, without a bridge",
        "14:02:41 Warning: Try 1, without a bridge: no answer after 30 seconds",
        "14:02:42 Try 2, obfs4: 12 bridges",
        "14:02:43 Bridge program: [notice] obfs4 is ready",
        "14:02:58 Bridge program: Connection to 192.0.2.7:443 was reset",
        "14:03:02 Tor: [notice] Bootstrapped 5%: connected to a bridge",
        "14:03:27 Warning: Try 2, obfs4: stopped at 5% after 45 seconds",
        "14:03:28 Try 3, Snowflake: 2 bridges",
        "14:03:31 Bridge program: [notice] Snowflake found a helper",
        "14:03:40 Tor: [notice] Bootstrapped 15%: loading the list of relays",
        "14:04:02 Tor: [notice] Bootstrapped 46%: loading relay descriptors",
        "14:04:26 Tor: [notice] Bootstrapped 75%: enough relays to build a route",
        "14:04:33 Tor: [notice] Bootstrapped 100%: done",
        "14:04:34 Tor is ready. Checking whether a website answers through it",
        "14:04:34 The system proxy is on",
        "14:04:35 Connected",
        "14:09:12 New identity",
        "14:12:50 Tor: [warn] A route failed and was built again",
    ];

    public static TheoryData<string, string, Colours, int, int, int> All => new()
    {
        { "log", "en", Colours.Dark, 100, 1000, 680 },
        { "log", "de", Colours.Light, 100, 1000, 680 },
        { "log", "fa", Colours.Dark, 100, 1000, 680 },
        { "log", "de", Colours.Dark, 150, 1500, 1020 },
        { "log", "en", Colours.Light, 100, 520, 900 },
        { "log", "fa", Colours.Light, 150, 760, 1300 },
        { "empty", "en", Colours.Dark, 100, 1000, 680 },
        { "empty", "de", Colours.Light, 150, 1000, 1020 },
        { "nothing", "fa", Colours.Dark, 100, 1000, 680 },
        { "detail", "en", Colours.Light, 100, 1000, 680 },
        { "report", "en", Colours.Dark, 100, 1000, 680 },
        { "report", "fa", Colours.Light, 150, 1000, 1020 },
        { "report", "de", Colours.Light, 100, 520, 900 },
    };

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string state, string language, Colours theme, int textSize, int width, int height)
    {
        await using var bench = await LogsPageTests.ShowAsync(Stage.Settings(language, theme, textSize), width, height);
        bench.Window.HasOwnBar = true;
        bench.Tell(Homes.Failed(ReasonCode.NothingAnswered, Homes.Try(Way.Direct, AttemptResult.Failed, 5, ReasonCode.NothingAnswered)));
        bench.Tell(Homes.Connected());
        LogsPageTests.Wait(bench);
        var page = LogsPageTests.Page(bench);
        page.ClearCommand.Execute(null);
        if (state != "empty") Write(bench);
        LogsPageTests.Wait(bench);
        if (state == "nothing") page.Search = "xyz";
        if (state == "detail") page.DetailCommand.Execute(null);

        // Its head names this computer, and the picture shall be the same on every one.
        if (state == "report")
        {
            page.OpenReport();
            page.Report = string.Join('\n', ["OnionHop 4.0.0", "2026-10-03 14:13:02 UTC", "Microsoft Windows 10.0.26100, X64, .NET 10.0.1", .. page.Report!.Split('\n')[3..]]);
        }

        StoredPicture.Compare($"page-logs-{state}-{language}-{theme}-{textSize}-{width}".ToLowerInvariant(), bench.Picture());
    }

    private static void Write(Start.AppBench bench)
    {
        foreach (var line in Lines)
        {
            bench.Time.AdjustTime(Homes.Noon.AddHours(-12) + TimeSpan.ParseExact(line[..8], "c", CultureInfo.InvariantCulture));
            bench.Book.Add(line[9..]);
        }
    }
}
