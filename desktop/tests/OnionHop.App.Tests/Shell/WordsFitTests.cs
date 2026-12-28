using System.Net;
using System.Net.NetworkInformation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Bridges;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Relays;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Net;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Shell;

/// <summary>German words are long, and with large letters every word is. Nothing that the program says may end in the middle.</summary>
public sealed class WordsFitTests
{
    private static readonly IReadOnlyList<PageKind> Pages = [PageKind.Bridges, PageKind.Settings, PageKind.Relays, PageKind.Logs, PageKind.About];

    /// <summary>These hold what other people have written, of any length. Each has a tip with the whole of it or a page of its own.</summary>
    private static readonly IReadOnlyList<string> OfAnyLength = ["address", "print", "name"];

    [AvaloniaTheory]
    [InlineData("en", 1000, 100)]
    [InlineData("de", 1000, 100)]
    [InlineData("fa", 1000, 100)]
    [InlineData("en", 760, 100)]
    [InlineData("de", 760, 100)]
    [InlineData("fa", 760, 100)]
    [InlineData("en", 1000, 150)]
    [InlineData("de", 1000, 150)]
    [InlineData("fa", 1000, 150)]
    [InlineData("de", 760, 150)]
    [InlineData("fa", 760, 150)]
    [InlineData("de", 1500, 150)]
    public async Task No_word_of_the_program_is_cut_off_on_any_page(string language, int width, int textSize)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language, textSize: textSize).With(SettingsRegistry.Bridges, BridgeUse.Own).With(SettingsRegistry.ShareLan, true));
        bench.Cards = [new NetworkCard("Ethernet", "", NetworkInterfaceType.Ethernet, IsUp: true, HasGateway: true, [IPAddress.Parse("192.0.2.7")])];
        bench.Data.Bridges.Update(_ => BridgeSamples.Five);
        bench.Data.Relays.Update(_ => RelayExamples.List);
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, 6000);
        bench.Window.Show();
        bench.Tell(Homes.Connected());

        var cut = new List<string>();
        foreach (var page in Pages)
        {
            bench.Window.Model.Page = page;
            await bench.Settings.LookingAround;
            if (page == PageKind.Bridges) bench.Bridges.Chosen.Select(0);
            foreach (var tab in page == PageKind.Settings ? Enum.GetValues<SettingsTab>() : [SettingsTab.General])
            {
                bench.Settings.MarkedTab = tab;
                bench.Settle();
                cut.AddRange(Words(bench).Where(IsCut).Select(text => $"{page} {(page == PageKind.Settings ? tab : null)}: {text.Text}"));
            }
        }

        Assert.True(cut.Count == 0, string.Join('\n', cut));
    }

    private static IEnumerable<TextBlock> Words(AppBench bench) => bench.Window.GetVisualDescendants().OfType<TextBlock>()
        .Where(text => text.IsEffectivelyVisible && !string.IsNullOrEmpty(text.Text) && !text.Classes.Intersect(OfAnyLength).Any());

    private static bool IsCut(TextBlock text)
    {
        if (text.TextLayout.TextLines.Any(line => line.HasCollapsed) || text.TextLayout.Width > text.Bounds.Width + 0.5) return true;

        // A field scrolls its text, so there the words are whole and still nobody can read their end.
        return text.FindAncestorOfType<ScrollViewer>() is { } viewer && text.FindAncestorOfType<TextBox>() is not null && text.TextLayout.Width > viewer.Bounds.Width + 0.5;
    }
}
