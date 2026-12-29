using System.Collections.Immutable;
using Avalonia.Headless.XUnit;
using OnionHop.App.Apps;
using OnionHop.App.Home;
using OnionHop.App.Settings;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Apps;

/// <summary>What the clicks on the page Apps change.</summary>
public sealed class AppsPageTests
{
    [AvaloniaFact]
    public async Task The_mode_is_the_same_as_on_Home()
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();

        page.Choices.Mode = CoverageMode.Computer;
        bench.Settle();
        Assert.Equal(CoverageMode.Computer, bench.Data.Settings.Current.Get(SettingsRegistry.Coverage));
        Assert.StartsWith("Everything goes through Tor", page.Ui.Sides, StringComparison.Ordinal);

        bench.Home.Choices.Mode = CoverageMode.Browser;
        bench.Settle();
        Assert.Equal((CoverageMode.Browser, false), ((CoverageMode)page.Choices.Mode!, page.Ui.HasRules));
    }

    [AvaloniaFact]
    public async Task Each_line_gives_its_own_program_another_way_and_keeps_its_place()
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();
        var line = page.Rows[2];

        foreach (var way in (TrafficPath[])[TrafficPath.Blocked, TrafficPath.Tor, TrafficPath.Blocked, TrafficPath.Direct])
        {
            line.TakeCommand.Execute(way);
            bench.Settle();
            Assert.Equal(AppSamples.Five.SetItem(2, new AppRule(AppSamples.Steam.Matcher, way)), Rules(bench));
            Assert.Equal((line, way), (page.Rows[2], page.Rows[2].Ui.Way));
        }

        Assert.Null(page.Chosen);
    }

    [AvaloniaFact]
    public async Task Programs_have_the_names_that_people_know_and_a_place()
    {
        await using var bench = await AppSamples.OpenAsync();

        Assert.Equal(["Firefox", "Telegram", "Steam", "old game", "updater"], bench.Page().Rows.Select(row => row.Ui.Name));
        Assert.Equal(["whole folder", "Microsoft Store", "whole folder", "old game.exe", "updater.exe"], bench.Page().Rows.Select(row => row.Ui.Detail));
        Assert.Equal(@"D:\Tools\updater.exe", bench.Page().Rows[4].Ui.Place);
    }

    [AvaloniaFact]
    public async Task A_program_of_this_computer_is_added_with_Tor_at_the_top_and_chosen()
    {
        await using var bench = await AppSamples.OpenAsync();
        var box = OpenAdd(bench);

        // Those with a rule are not offered a second time.
        Assert.Equal(["VLC media player", "Signal"], box.Hits.Select(hit => hit.Text));
        box.Search = "vlc";
        box.TakeFirstCommand.Execute(null);
        bench.Settle();

        Assert.Equal(new AppRule(new AppMatcher(MatchKind.AppFolder, @"C:\Program Files\VideoLAN\VLC"), TrafficPath.Tor), Rules(bench)[0]);
        Assert.Equal(6, Rules(bench).Length);
        Assert.Equal(("VLC media player", null), (bench.Apps.Chosen!.Ui.Name, bench.Apps.Sheet));
    }

    [AvaloniaFact]
    public async Task A_program_with_a_Tor_of_its_own_stays_outside_the_tunnel()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Outside.Apps.There = [AppSamples.TorBrowser];
        var box = OpenAdd(bench);
        box.Taken = box.Hits.Single().Value;
        bench.Settle();

        Assert.Equal(new AppRule(AppSamples.TorBrowser.Matcher, TrafficPath.Direct), Rules(bench)[0]);
        Assert.Equal("It brings its own Tor, so Direct is right for it.", bench.Apps.Ui.Foot.Text);
    }

    [AvaloniaFact]
    public async Task A_program_that_is_not_here_is_added_by_its_name_with_blanks_and_without_exe_3_13()
    {
        await using var bench = await AppSamples.OpenAsync();
        var box = OpenAdd(bench);
        box.Search = "  My Other Game ";

        Assert.Equal(("No other app found.", "Add My Other Game.exe by its name"), (box.Empty, box.ByName));
        box.TakeFirstCommand.Execute(null);
        bench.Settle();
        Assert.Equal(new AppRule(new AppMatcher(MatchKind.Name, "My Other Game.exe"), TrafficPath.Tor), Rules(bench)[0]);
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData(@"C:\Games\game.exe")]
    public async Task What_cannot_be_the_name_of_a_program_is_not_offered(string typed)
    {
        await using var bench = await AppSamples.OpenAsync();
        var box = OpenAdd(bench);
        box.Search = typed;
        box.AddByNameCommand.Execute(null);
        bench.Settle();

        Assert.Equal("", box.ByName);
        Assert.Equal(AppSamples.Five, Rules(bench));
    }

    [AvaloniaFact]
    public async Task A_program_with_a_rule_is_only_chosen_when_somebody_adds_it_again()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Files.Program = @"E:\steam.exe";
        bench.Outside.Apps.OnRead = _ => AppSamples.Steam;
        await OpenAdd(bench).ChooseFileCommand.ExecuteAsync(null);
        bench.Settle();

        Assert.Equal(AppSamples.Five, Rules(bench));
        Assert.Equal("Steam", bench.Apps.Chosen!.Ui.Name);
    }

    [AvaloniaFact]
    public async Task A_file_is_read_before_it_becomes_a_rule_and_says_when_it_cannot_be_one()
    {
        await using var bench = await AppSamples.OpenAsync();
        var box = OpenAdd(bench);
        bench.Files.Program = @"C:\Users\Jane Doe\Desktop\starter.exe";

        await box.ChooseFileCommand.ExecuteAsync(null);
        Assert.Equal("This file only starts another program. Start that one and choose it in the list.", box.Problem);

        bench.Outside.Apps.OnRead = file => throw new IOException($"{file} is gone");
        await box.ChooseFileCommand.ExecuteAsync(null);
        Assert.Equal("OnionHop cannot read this file.", box.Problem);
        Assert.DoesNotContain(bench.Log, line => line.Contains("Jane", StringComparison.Ordinal));

        // The real path, not the link that was chosen.
        bench.Outside.Apps.OnRead = _ => new AppEntry("Reader", @"D:\Real\reader.exe", new AppMatcher(MatchKind.ExactPath, @"D:\Real\reader.exe"));
        await box.ChooseFileCommand.ExecuteAsync(null);
        bench.Settle();
        Assert.Equal(new AppMatcher(MatchKind.ExactPath, @"D:\Real\reader.exe"), Rules(bench)[0].App);
    }

    [AvaloniaFact]
    public async Task While_the_computer_is_searched_the_sheet_says_so_and_does_not_speak_of_nothing_found()
    {
        await using var bench = await AppSamples.OpenAsync();
        var searching = new TaskCompletionSource();
        bench.Outside.Apps.Looking = searching.Task;
        var box = OpenAdd(bench);

        Assert.Equal("Looking for the apps on this computer.", box.Empty);
        searching.SetResult();
        bench.Settle();
        Assert.Equal(("", 2), (box.Empty, box.Hits.Length));
    }

    [AvaloniaFact]
    public async Task A_removed_rule_comes_back_at_its_place_and_another_change_takes_the_way_back_away()
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();
        page.Chosen = page.Rows[1];
        Do(bench, AppsAction.Remove);
        Assert.Equal((4, "Telegram has no rule any more."), (Rules(bench).Length, page.Ui.Foot.Text));

        Do(bench, AppsAction.Undo);
        Assert.Equal(AppSamples.Five, Rules(bench));
        Assert.Equal("Choose an app in the list to give it a new route or remove it.", page.Ui.Foot.Text);

        page.Chosen = page.Rows[1];
        Do(bench, AppsAction.Remove);
        page.Rows[0].TakeCommand.Execute(TrafficPath.Blocked);
        bench.Settle();
        Assert.DoesNotContain(page.Ui.Foot.Buttons, button => button.Action == AppsAction.Undo);
    }

    [AvaloniaFact]
    public async Task A_program_of_OnionHop_3_is_kept_by_its_name_until_it_was_seen_and_then_by_its_place()
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();
        page.Chosen = page.Rows[3];
        Assert.Equal("Found by its name, so every program called old game.exe counts.", page.Ui.Foot.Text);
        Assert.DoesNotContain(page.Ui.Foot.Buttons, button => button.Action == AppsAction.UseItsPlace);

        bench.Outside.Apps.There = [.. bench.Outside.Apps.There, AppSamples.Installed("Old Game", "Old Game", "OLD GAME.EXE")];
        page.Open();
        bench.Settle();
        Assert.Equal(AppSamples.Five, Rules(bench));

        Do(bench, AppsAction.UseItsPlace);
        Assert.Equal(AppSamples.Five.SetItem(3, new AppRule(new AppMatcher(MatchKind.AppFolder, @"C:\Program Files\Old Game"), TrafficPath.Direct)), Rules(bench));
        Assert.Equal("Old Game", page.Chosen!.Ui.Name);
    }

    [AvaloniaFact]
    public async Task A_new_route_is_only_for_the_chosen_program()
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();
        bench.Tell(AppSamples.Connected(bench.Data.Settings.Current));
        page.Chosen = page.Rows[0];

        Do(bench, AppsAction.NewRoute);
        Assert.Equal([@"new route for C:\Program Files\Mozilla Firefox"], bench.Connection.Calls);
        Assert.Equal("New route for Firefox. Its open downloads start again, other apps keep theirs.", page.Ui.Foot.Text);

        bench.Connection.NewRoute = RouteNews.TooSoon;
        Do(bench, AppsAction.NewRoute);
        Assert.DoesNotContain("New route for", page.Ui.Foot.Text, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_route_is_not_talked_about_any_more_when_its_tunnel_has_ended(bool isStillConnected)
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();
        bench.Tell(AppSamples.Connected(bench.Data.Settings.Current));
        page.Chosen = page.Rows[0];
        Do(bench, AppsAction.NewRoute);

        var connected = AppSamples.Connected(bench.Data.Settings.Current);
        bench.Tell(connected with { Notices = ConnectionNotices.NoIpv6InTunnel });
        Assert.StartsWith("New route for Firefox.", page.Ui.Foot.Text, StringComparison.Ordinal);

        bench.Tell(isStillConnected ? connected with { Tunnel = TunnelCarrying.No } : Snapshot.Off);
        Assert.DoesNotContain("New route for", page.Ui.Foot.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_program_with_its_own_Tor_is_set_to_direct_by_the_button_beside_the_notice()
    {
        await using var bench = await AppSamples.OpenAsync(Stage.Settings().In(CoverageMode.Computer));
        bench.Outside.Apps.There = [AppSamples.TorBrowser];
        var page = bench.Page();

        page.DoCommand.Execute(page.Ui.Notices.Single().Button);
        bench.Settle();
        Assert.Equal([new AppRule(AppSamples.TorBrowser.Matcher, TrafficPath.Direct)], Rules(bench));
        Assert.Empty(page.Ui.Notices);
    }

    [AvaloniaFact]
    public async Task The_program_that_loads_the_pages_of_an_app_gets_the_same_rule_by_the_button_beside_the_notice()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Outside.Apps.There = [AppSamples.Telegram with { PagesBy = AppSamples.WebView.Matcher }, AppSamples.WebView];
        var page = bench.Page();

        page.DoCommand.Execute(page.Ui.Notices.Single().Button);
        bench.Settle();
        Assert.Equal(new AppRule(AppSamples.WebView.Matcher, TrafficPath.Tor), Rules(bench)[0]);
        Assert.Empty(page.Ui.Notices);
    }

    [AvaloniaFact]
    public async Task A_rule_whose_program_is_not_here_any_more_says_that_it_does_nothing()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Outside.Apps.Missing = [AppSamples.Five[4].App];
        var page = bench.Page();
        Assert.Equal([null, null, null, null, "Not found on this computer right now, so this rule does nothing."], page.Rows.Select(row => row.Ui.Problem));

        bench.Outside.Apps.Missing = [];
        page.Open();
        bench.Settle();
        Assert.All(page.Rows, row => Assert.Null(row.Ui.Problem));
    }

    /// <summary>A game shop has its games in its own folder, and somebody can want another way for one of them.</summary>
    [AvaloniaFact]
    public async Task A_program_inside_the_folder_of_another_rule_can_get_one_of_its_own()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Outside.Apps.There = [AppSamples.Steam, AppSamples.Installed("Game", @"Steam\steamapps\common\Game", "game.exe")];

        Assert.Equal(["Game"], OpenAdd(bench).Hits.Select(hit => hit.Text));
    }

    [AvaloniaFact]
    public async Task Websites_get_a_way_and_what_is_no_website_gets_a_sentence()
    {
        await using var bench = await AppSamples.OpenAsync();
        var box = OpenSites(bench);

        box.Typed = "https://www.example.org/news?today";
        box.AddCommand.Execute(TrafficPath.Direct);
        box.Typed = "203.0.113.0/24";
        box.AddCommand.Execute(TrafficPath.Blocked);
        Assert.Equal([new SiteRule(SiteKind.AddressRange, "203.0.113.0/24", TrafficPath.Blocked), new SiteRule(SiteKind.Domain, "www.example.org", TrafficPath.Direct)], Sites(bench));
        Assert.Equal("", box.Typed);

        box.Typed = "two words";
        box.AddCommand.Execute(TrafficPath.Direct);
        Assert.Equal(("This is neither a website nor an address.", "two words", 2), (box.Problem, box.Typed, Sites(bench).Length));
    }

    [AvaloniaFact]
    public async Task A_country_is_chosen_from_a_list_and_a_kind_of_website_has_a_name()
    {
        await using var bench = await AppSamples.OpenAsync();
        var box = OpenSites(bench);

        box.Kind = SiteKind.Country;
        box.AddCommand.Execute(TrafficPath.Direct);
        Assert.Equal("Choose a country first.", box.Problem);
        box.Country = "AT";
        box.AddCommand.Execute(TrafficPath.Direct);
        box.Kind = SiteKind.Category;
        box.Typed = "category-ads-all";
        box.AddCommand.Execute(TrafficPath.Blocked);
        bench.Settle();

        Assert.Equal(["Ads and trackers", "Austria"], box.Rows.Select(row => row.Ui.Name));
        Assert.All(box.Rows, row => Assert.StartsWith("This list is missing", row.Ui.Problem, StringComparison.Ordinal));
        Assert.Equal("2 rules", bench.Apps.Ui.Sites);
    }

    [AvaloniaFact]
    public async Task A_website_changes_its_way_goes_and_comes_back()
    {
        await using var bench = await AppSamples.OpenAsync(Stage.Settings().In(CoverageMode.Apps, AppSamples.Five).With(SettingsRegistry.Sites, AppSamples.Sites));
        var box = OpenSites(bench);

        box.Rows[0].TakeCommand.Execute(TrafficPath.Blocked);
        bench.Settle();
        Assert.Equal(AppSamples.Sites[0] with { Path = TrafficPath.Blocked }, Sites(bench)[0]);

        box.Rows[1].RemoveCommand.Execute(null);
        bench.Settle();
        Assert.Equal(("198.51.100.0/24 has no rule any more.", 3), (box.Removed, Sites(bench).Length));
        box.UndoCommand.Execute(null);
        bench.Settle();
        Assert.Equal(("", 4), (box.Removed, Sites(bench).Length));
    }

    [AvaloniaFact]
    public async Task The_row_in_the_settings_opens_the_websites()
    {
        await using var bench = await AppSamples.OpenAsync();
        bench.Window.Model.Page = PageKind.Settings;
        bench.Settings.MarkedTab = SettingsTab.Advanced;
        var row = bench.Settings.Groups.SelectMany(group => group.Rows).OfType<LinkRowModel>().Single(row => row.Row.Id == RowId.SiteRules);

        await row.OpenCommand.ExecuteAsync(null);
        bench.Settle();
        Assert.Equal(PageKind.Apps, bench.Window.Model.Page);
        Assert.IsType<SitesBox>(bench.Apps.Sheet);
    }

    [AvaloniaFact]
    public async Task In_another_language_everything_is_said_again()
    {
        await using var bench = await AppSamples.OpenAsync();
        var page = bench.Page();
        page.Chosen = page.Rows[1];
        Do(bench, AppsAction.Remove);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Language, "de"));
        bench.Settle();
        Assert.Equal("Telegram hat keine Regel mehr.", page.Ui.Foot.Text);
        Assert.Equal("ganzer Ordner", page.Rows[0].Ui.Detail);
    }

    private static AddBox OpenAdd(AppBench bench)
    {
        bench.Page();
        Do(bench, AppsAction.Add);
        return Assert.IsType<AddBox>(bench.Apps.Sheet);
    }

    private static SitesBox OpenSites(AppBench bench)
    {
        bench.Page().OpenSitesCommand.Execute(null);
        return Assert.IsType<SitesBox>(bench.Apps.Sheet);
    }

    private static void Do(AppBench bench, AppsAction action)
    {
        bench.Apps.DoCommand.Execute(bench.Apps.Ui.Foot.Buttons.Single(button => button.Action == action));
        bench.Settle();
    }

    private static ImmutableArray<AppRule> Rules(AppBench bench) => bench.Data.Settings.Current.Get(SettingsRegistry.Apps);

    private static ImmutableArray<SiteRule> Sites(AppBench bench) => bench.Data.Settings.Current.Get(SettingsRegistry.Sites);
}
