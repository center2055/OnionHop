using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using OnionHop.App.About;
using OnionHop.App.Controls;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.About;

public sealed class AboutPageTests
{
    [AvaloniaFact]
    public async Task The_page_says_its_version_and_the_versions_of_what_is_inside()
    {
        await using var bench = await ShowAsync();
        Assert.Equal("Version 4.0.0", Text(bench, "VersionLine"));
        Assert.Matches(@"^With Tor \d+\.\d+\.\d+\.\d+ and sing-box \d+\.\d+\.\d+$", Text(bench, "InsideLine"));
    }

    /// <summary>In 3.12 one of them led nowhere (#100). Whoever changes this list opens the new address first.</summary>
    [AvaloniaFact]
    public async Task Every_link_leads_to_a_page_that_somebody_has_opened()
    {
        await using var bench = await ShowAsync();
        foreach (var row in bench.Window.GetVisualDescendants().OfType<ItemsControl>().Single(list => list.Name == "LinkList").GetVisualDescendants().OfType<LinkRow>()) row.Command!.Execute(row.CommandParameter);
        Assert.Equal(
            [
                "https://github.com/center2055/OnionHop/issues",
                "https://t.me/centerhop",
                "https://discord.gg/y3MVspPzKQ",
                "https://ko-fi.com/center2055",
                "https://www.onionhop.de/",
            ],
            bench.Outside.Opened);
        Assert.Empty(bench.Outside.Asked);
    }

    [AvaloniaFact]
    public async Task The_way_of_the_links_is_named_only_while_it_is_known()
    {
        await using var bench = await ShowAsync();
        foreach (var now in new[]
        {
            Snapshots.Off, Snapshots.Connecting, Snapshots.Reconnecting, Homes.Connected() with { SystemProxyOn = false }, Homes.Connected(new Coverage.PortOnly()),
            Homes.Connected(new Coverage.WholeComputer([])) with { SystemProxyOn = true },
        })
        {
            bench.Tell(now);
            Assert.False(Find<TextBlock>(bench, "LinksHint").IsVisible, $"{now.State} {now.Coverage}");
        }

        bench.Tell(Homes.Connected());
        Assert.Equal((true, "They open in your browser, through Tor."), (Find<TextBlock>(bench, "LinksHint").IsVisible, Text(bench, "LinksHint")));
    }

    /// <summary>Where the news are needed most, no website opens.</summary>
    [AvaloniaFact]
    public async Task What_is_new_is_read_inside_and_Escape_leads_back()
    {
        await using var bench = await ShowAsync();
        Press<LinkRow>(bench, "News");
        var sheet = bench.Window.GetVisualDescendants().OfType<Sheet>().Single(sheet => sheet.IsEffectivelyVisible);
        Assert.Equal("What is new", sheet.Title);
        Assert.InRange(sheet.GetVisualDescendants().OfType<SettingRow>().Count(row => row.Title!.Length > 0 && row.Hint!.Length > 0), 5, 12);
        Assert.Empty(bench.Outside.Opened);

        bench.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Null(Page(bench).Sheet);
    }

    [AvaloniaFact]
    public async Task A_licence_leads_back_to_the_list_and_the_list_to_the_page()
    {
        await using var bench = await ShowAsync();
        Press<LinkRow>(bench, "Licences");
        Page(bench).OpenLicenceCommand.Execute(BuiltIn.OnionHop);
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", string.Join('\n', Assert.IsType<LicenceSheet>(Page(bench).Sheet).Lines), StringComparison.Ordinal);

        Page(bench).CloseSheetCommand.Execute(null);
        Assert.IsType<LicencesSheet>(Page(bench).Sheet);
        Page(bench).CloseSheetCommand.Execute(null);
        Assert.Null(Page(bench).Sheet);

        // Whoever comes back from another page finds the page itself.
        Page(bench).OpenNewsCommand.Execute(null);
        bench.Window.Model.Page = PageKind.Home;
        bench.Window.Model.Page = PageKind.About;
        Assert.Null(Page(bench).Sheet);
    }

    [AvaloniaFact]
    public async Task A_licence_with_thousands_of_lines_costs_no_more_than_what_can_be_seen_and_starts_at_its_top()
    {
        await using var bench = await ShowAsync();
        Press<LinkRow>(bench, "Licences");
        var scroll = bench.Window.GetVisualDescendants().OfType<ScrollViewer>().Single(scroll => scroll.Name == "PageScroll");
        scroll.Offset = new Vector(0, 600);
        Stage.Settle();
        Assert.Equal(600, scroll.Offset.Y);

        Page(bench).OpenLicenceCommand.Execute(BuiltIn.Parts.Single(part => part.Name == "SkiaSharp, Skia"));
        bench.Settle();

        var text = bench.Window.GetVisualDescendants().OfType<ItemsControl>().Single(list => list.Name == "LicenceText");
        Assert.InRange(text.ItemCount, 2000, 5000);
        Assert.InRange(text.GetRealizedContainers().Count(), 10, 90);
        Assert.Equal(0, scroll.Offset.Y);
        Assert.InRange(scroll.Extent.Height, 10_000, 200_000);
    }

    [AvaloniaFact]
    public async Task A_text_that_is_not_on_this_computer_opens_as_a_website()
    {
        await using var bench = await ShowAsync();
        var row = Page(bench).LicencesFor("linux-x64").Rows.Single(row => row.Part.Name == "IPFire location database");
        Assert.Equal("creativecommons.org", row.Place);

        Page(bench).OpenLicenceCommand.Execute(row.Part);

        Assert.Equal(["https://creativecommons.org/licenses/by-sa/4.0/"], bench.Outside.Opened);
        Assert.Null(Page(bench).Sheet);
    }

    /// <summary>The licences lie beside the app. The folder where Tor runs has only what Tor needs.</summary>
    [AvaloniaFact]
    public async Task The_licence_of_a_program_is_read_from_the_package()
    {
        await using var bench = await ShowAsync();
        Directory.CreateDirectory(Path.Combine(bench.Outside.Package, "licences"));
        File.WriteAllText(Path.Combine(bench.Outside.Package, "licences", "tor.txt"), "The words\r\nof Tor");
        var row = Page(bench).LicencesFor("linux-x64").Rows.Single(row => row.Part.Name == "Tor");
        Assert.Null(row.Place);

        Page(bench).OpenLicenceCommand.Execute(row.Part);

        Assert.Equal(["The words", "of Tor"], Assert.IsType<LicenceSheet>(Page(bench).Sheet).Lines);
        Assert.Empty(bench.Outside.Opened);
    }

    [AvaloniaFact]
    public async Task Another_language_changes_every_word_at_once()
    {
        await using var bench = await ShowAsync();
        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.Language, "de"));
        bench.Settle();
        Assert.StartsWith("Mit Tor ", Text(bench, "InsideLine"), StringComparison.Ordinal);
        Assert.Equal("Problem melden", Page(bench).Links[0].Title);
        Assert.Equal("Suchen", Page(bench).UpdateButton);
    }

    internal static AboutViewModel Page(AppBench bench) => bench.Window.Model.About;

    internal static async Task<AppBench> ShowAsync(AppSettings? settings = null, int width = 1000, int height = 680)
    {
        var bench = await AppBench.OpenAsync(settings);
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Window.Model.Page = PageKind.About;
        bench.Settle();
        return bench;
    }

    private static T Find<T>(AppBench bench, string name)
        where T : Control => bench.Window.GetVisualDescendants().OfType<AboutView>().Single().GetVisualDescendants().OfType<T>().Single(part => part.Name == name);

    private static string? Text(AppBench bench, string name) => Find<TextBlock>(bench, name).Text;

    private static void Press<T>(AppBench bench, string name)
        where T : Button
    {
        Find<T>(bench, name).Command!.Execute(null);
        bench.Settle();
    }
}
