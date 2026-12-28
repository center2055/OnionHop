using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using OnionHop.App.Bridges;
using OnionHop.App.Controls;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Settings;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Bridges;

/// <summary>What only the drawn page can show: the mouse, the keys, the places of the parts.</summary>
public sealed class BridgesViewTests
{
    [AvaloniaFact]
    public async Task A_click_chooses_a_line_and_a_second_one_lets_it_go()
    {
        await using var bench = await OpenAsync();

        Stage.Click(bench.Window, Lines(bench)[1]);
        Assert.Equal([1], bench.Bridges.Chosen.SelectedIndexes);
        Stage.Click(bench.Window, Lines(bench)[1]);
        Assert.Empty(bench.Bridges.Chosen.SelectedIndexes);
    }

    [AvaloniaFact]
    public async Task Several_lines_are_chosen_with_Ctrl_and_the_keys_copy_and_delete_them()
    {
        await using var bench = await OpenAsync();
        Stage.Click(bench.Window, Lines(bench)[0]);
        var place = Lines(bench)[2].TranslatePoint(new Point(200, 20), bench.Window)!.Value;
        bench.Window.MouseDown(place, MouseButton.Left, RawInputModifiers.Control);
        bench.Window.MouseUp(place, MouseButton.Left, RawInputModifiers.Control);
        Stage.Settle();

        Stage.Press(bench.Window, PhysicalKey.C, RawInputModifiers.Control);
        Assert.Equal($"{BridgeSamples.Five.All[0].Text}\n{BridgeSamples.Five.All[2].Text}", await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(bench.Window.Clipboard!));

        Stage.Press(bench.Window, PhysicalKey.Delete);
        Assert.Equal(("2 bridges deleted", 3), (bench.Bridges.Ui.Foot.Text, bench.Data.Bridges.Current.All.Length));
    }

    [AvaloniaFact]
    public async Task Escape_lets_the_chosen_lines_go()
    {
        await using var bench = await OpenAsync();
        Stage.Click(bench.Window, Lines(bench)[1]);

        Stage.Press(bench.Window, PhysicalKey.Escape);

        Assert.Empty(bench.Bridges.Chosen.SelectedIndexes);
    }

    [AvaloniaFact]
    public async Task Escape_closes_the_box_and_the_page_is_there_again()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.AddCommand.Execute(null);
        bench.Settle();
        Assert.IsType<TextBox>(bench.Window.FocusManager!.GetFocusedElement());

        Stage.Press(bench.Window, PhysicalKey.Escape);

        Assert.True(bench.Bridges.IsUsual);
    }

    /// <summary>#56, #69. After ten bridges were pasted the list stood at its end and stayed there, so the one in use was not to be seen.</summary>
    [AvaloniaFact]
    public async Task Whoever_comes_back_to_the_page_finds_the_bridge_in_use_on_top()
    {
        await using var bench = await OpenAsync();
        bench.Data.Bridges.Update(_ => OwnBridges.Empty.With([.. BridgeSamples.Many(12).Split('\n').Select(line => new OwnBridge(line))]));
        bench.Settle();
        var table = Visible<BridgeTable>(bench).Single();
        table.ScrollIntoView(11);
        bench.Settle();
        var used = bench.Bridges.Rows[4];
        bench.Tell(BridgeSamples.Through(used.Bridge.Text));
        bench.Settle();
        Assert.NotEqual(used, Lines(bench)[0].DataContext);

        bench.Window.Model.Page = PageKind.Home;
        bench.Settle();
        bench.Window.Model.Page = PageKind.Bridges;
        bench.Settle();

        Assert.Equal((used, true), (Lines(bench)[0].DataContext, used.Ui.IsInUse));
        Assert.Equal(0, table.Scroll!.Offset.Y);
    }

    /// <summary>Also when no bridge uses them now, because the row says so.</summary>
    [AvaloniaTheory]
    [InlineData(BridgeUse.Snowflake)]
    [InlineData(BridgeUse.Own)]
    public async Task The_row_about_the_front_addresses_leads_to_them_in_the_settings(BridgeUse use)
    {
        await using var bench = await OpenAsync(height: 400);
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Bridges, use));

        bench.Bridges.OpenFrontsCommand.Execute(null);
        bench.Settle();

        Assert.Equal(PageKind.Settings, bench.Window.Model.Page);
        var field = Rows.Control<EntryBox>(bench, RowId.Fronts);
        Assert.Equal(use == BridgeUse.Snowflake, field.IsFocused);
        Assert.InRange(field.TranslatePoint(default, bench.Window)!.Value.Y, 0, bench.Window.Height - field.Bounds.Height);
    }

    /// <summary>An address in the wrong order is another address.</summary>
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("fa")]
    public async Task Addresses_and_bridge_lines_are_read_from_left_to_right(string language)
    {
        await using var bench = await OpenAsync(language);
        Assert.All(Visible<TextBlock>(bench).Where(text => text.Text is { } words && words.Contains("192.0.2.", StringComparison.Ordinal)), IsLeftToRight);
        Assert.Equal(5, Visible<TextBlock>(bench).Count(text => text.Classes.Contains("where")));

        bench.Bridges.AddCommand.Execute(null);
        ((PasteBox)bench.Bridges.Sheet!).Text = BridgeSamples.Five.All[0].Text;
        bench.Settle();
        Assert.Equal(FlowDirection.LeftToRight, Visible<TextBox>(bench).Single().FlowDirection);

        static void IsLeftToRight(TextBlock text) => Assert.Equal(FlowDirection.LeftToRight, text.FlowDirection);
    }

    /// <summary>The words of the longest language in the smallest window: nothing may be cut off, lie over something else or leave its card.</summary>
    [AvaloniaTheory]
    [InlineData("en", 1000, 680, 100)]
    [InlineData("de", 1000, 680, 100)]
    [InlineData("fa", 1000, 680, 100)]
    [InlineData("de", 760, 560, 100)]
    [InlineData("fa", 760, 560, 100)]
    [InlineData("de", 1500, 960, 100)]
    [InlineData("de", 1000, 680, 150)]
    [InlineData("de", 760, 560, 150)]
    [InlineData("fa", 760, 560, 150)]
    public async Task Every_button_has_its_place_in_every_window(string language, int width, int height, int textSize)
    {
        await using var bench = await OpenAsync(language, width, height, textSize);
        bench.Bridges.Chosen.Select(1);
        bench.Settle();

        var parts = Visible<Control>(bench).Where(part => (part is Button or ChoiceBox || part.Name is "ListTitle" or "FootAddress") && part.TemplatedParent is null && !part.Classes.Contains("copyRow")).ToList();
        Assert.True(parts.Count >= 16, $"Only {parts.Count} parts");
        Assert.All(parts, part =>
        {
            var (name, place) = (part.Name ?? (part as Button)?.Content, PlaceOf(part, bench));
            var card = part.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("card"));
            Assert.True(PlaceOf(card, bench).Inflate(0.5).Contains(place), $"{name} leaves its card");
            Assert.All(parts.Where(other => other != part), other => Assert.False(place.Deflate(1).Intersects(PlaceOf(other, bench).Deflate(1)), $"{name} lies over {other.Name ?? (other as Button)?.Content}"));
            Assert.All(part.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible), text => Assert.True(text.TextLayout.WidthIncludingTrailingWhitespace <= text.Bounds.Width + 0.5, $"{text.Text} is cut off"));
        });
    }

    /// <summary>
    /// A list of 5,000 is what people bring from other tools. Only the lines that somebody sees are drawn, so neither the page
    /// nor a scan gets slow by it. The limit is far above what it needs, so that a busy computer does not fail it.
    /// </summary>
    /// <summary>Whoever has more bridges than fit has to see it before they press a button, and not after they have scrolled.</summary>
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("de")]
    public async Task What_reconnects_Tor_is_seen_beside_the_buttons_also_with_a_long_list(string language)
    {
        await using var bench = await OpenAsync(language);
        bench.Data.Bridges.Update(_ => OwnBridges.Empty.With(OwnBridges.Read(BridgeSamples.Many(40))));
        bench.Tell(BridgeSamples.Through(bench.Data.Bridges.Current.All[0].Text));

        var sentence = bench.Window.GetVisualDescendants().OfType<Notice>().Single(notice => notice.Name == "Reconnects");

        Assert.InRange(sentence.TranslatePoint(new Point(0, sentence.Bounds.Height), bench.Window)!.Value.Y, 1, bench.Window.Bounds.Height);
    }

    [AvaloniaFact]
    public async Task Five_thousand_bridges_do_not_slow_the_page()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.AddCommand.Execute(null);
        var watch = Stopwatch.StartNew();
        ((PasteBox)bench.Bridges.Sheet!).Text = BridgeSamples.Many(5000);
        ((PasteBox)bench.Bridges.Sheet!).AddCommand.Execute(null);
        bench.Settle();
        bench.Bridges.LetGoCommand.Execute(null);
        bench.Settle();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Adding took {watch.Elapsed}");
        Assert.Equal((5005, "That is a long list. Start a scan first, then use only the ones that answer."), (bench.Bridges.Rows.Count, bench.Bridges.Ui.Foot.Text));
        Assert.InRange(Lines(bench).Count, 5, 20);

        watch.Restart();
        bench.Bridges.ScanCommand.Execute(null);
        for (var i = 0; i < 1000; i++) bench.Connection.Scan!.IsSilent(i);
        bench.Settle();
        for (var i = 0; i < 100; i++) bench.Tell(Snapshot.Off with { Traffic = new TrafficCount(i, i) });
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"A thousand answers took {watch.Elapsed}");
        Assert.StartsWith("Tested: 1", bench.Bridges.Ui.ScanLine, StringComparison.Ordinal);
    }

    /// <summary>#81, #98: people post the log in public. Nothing of a bridge stands in it, also not of a refused line or a file.</summary>
    [AvaloniaFact]
    public async Task Nothing_of_a_bridge_gets_into_the_log()
    {
        await using var bench = await OpenAsync();
        bench.Files.Text = $"{BridgeSamples.WebTunnel("secret.example.org", 8)}\nobfs4 192.0.2.77 cut";
        await bench.Bridges.ImportCommand.ExecuteAsync(null);
        bench.Bridges.CloseSheetCommand.Execute(null);
        bench.Bridges.ScanCommand.Execute(null);
        bench.Connection.Scan!.Works(0, 20);
        bench.Connection.Scan.End();
        bench.Settle();
        bench.Files.IsBroken = true;
        await bench.Bridges.ImportCommand.ExecuteAsync(null);
        await bench.Bridges.ExportCommand.ExecuteAsync(null);

        Assert.Contains(bench.Log, line => line.Contains("could not be read", StringComparison.Ordinal));
        Assert.All(bench.Log, line => Assert.DoesNotMatch(@"Jane|192\.0\.2|198\.51\.100|example\.|cert=|0{20}", line));
    }

    private static List<ListBoxItem> Lines(AppBench bench) => [.. Visible<ListBoxItem>(bench).Where(item => item.FindAncestorOfType<BridgeTable>() is not null).OrderBy(item => PlaceOf(item, bench).Y)];

    private static IEnumerable<T> Visible<T>(AppBench bench)
        where T : Control => bench.Window.GetVisualDescendants().OfType<BridgesView>().Single().GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static Rect PlaceOf(Control control, AppBench bench) => new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(bench.Window)!.Value);

    private static async Task<AppBench> OpenAsync(string language = "en", int width = 1000, int height = 680, int textSize = 100)
    {
        var bench = await AppBench.OpenAsync(Stage.Settings(language, textSize: textSize).With(SettingsRegistry.Bridges, BridgeUse.Own));
        bench.Data.Bridges.Update(_ => BridgeSamples.Five);
        bench.Show(width, height);
        return bench;
    }
}
