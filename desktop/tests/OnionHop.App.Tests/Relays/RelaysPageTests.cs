using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Relays;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Relays;

/// <summary>What happens when somebody uses the page Relays.</summary>
public sealed class RelaysPageTests
{
    private static string Kestrel => RelayExamples.Kestrel.Fingerprint;

    [AvaloniaFact]
    public async Task A_click_on_a_country_chooses_it_at_once_and_opens_its_relays()
    {
        await using var bench = await ShowAsync();
        Click(bench, "CountryList", "SE");
        Assert.Equal((null, "SE"), Exit(bench));
        Assert.Equal(["", Kestrel], Lines(bench, "RelayList").Take(2).Select(line => (string)line.Value!));

        Click(bench, "RelayList", Kestrel);
        Assert.Equal((Kestrel, null), Exit(bench));
        Click(bench, "RelayList", "");
        Assert.Equal((null, "SE"), Exit(bench));
        Click(bench, "CountryList", "");
        Assert.Equal((null, null), Exit(bench));
    }

    /// <summary>It is marked already, so nothing about the mark would change.</summary>
    [AvaloniaFact]
    public async Task A_click_on_the_country_of_the_chosen_relay_gives_up_the_relay()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.ExitRelay, Kestrel));
        Click(bench, "CountryList", "SE");
        Assert.Equal((null, "SE"), Exit(bench));
    }

    [AvaloniaFact]
    public async Task The_first_relay_is_a_choice_of_its_own()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.ExitCountry, "SE"));
        Page(bench).End = RelayEnd.First;
        Stage.Settle();
        Click(bench, "CountryList", "DE");
        Click(bench, "RelayList", RelayExamples.Find("blackbird").Fingerprint);
        var now = bench.Data.Settings.Current;
        Assert.Equal((RelayExamples.Find("blackbird").Fingerprint, null, "SE"), (now.Get(SettingsRegistry.EntryRelay), now.Get(SettingsRegistry.EntryCountry), now.Get(SettingsRegistry.ExitCountry)));
    }

    /// <summary>In 3.x a list that was filled again put its first line into the settings (#57).</summary>
    [AvaloniaFact]
    public async Task A_new_list_never_changes_the_choice()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.ExitRelay, Kestrel));
        bench.Connection.OnReadRelays = _ => Task.FromResult<RelayList?>(new RelayList(Homes.Noon, [new Relay(new string('A', 40), "other", "NL", 1, true, true)]));
        bench.Tell(Snapshots.Connected);
        Page(bench).End = RelayEnd.First;
        Page(bench).Search = "nl";
        Stage.Settle();
        Page(bench).End = RelayEnd.Exit;
        Page(bench).Search = "";
        Stage.Settle();
        Assert.Equal((Kestrel, null), Exit(bench));
        Assert.Equal(["", Kestrel, "NL"], Lines(bench, "CountryList").Select(line => (string)line.Value!));

        Click(bench, "CountryList", Kestrel);
        Assert.Equal((Kestrel, null), Exit(bench));

        // A list that is filled again can say it by itself.
        Page(bench).Country = Kestrel;
        Assert.Equal((Kestrel, null), Exit(bench));
    }

    [AvaloniaFact]
    public async Task What_Home_chooses_is_marked_here_too()
    {
        await using var bench = await ShowAsync();
        bench.Home.Choices.Exit = "NL";
        bench.Settle();
        Assert.Equal(("NL", "NL"), (Page(bench).Country, Page(bench).OpenCountry));
        Assert.Contains("open", Line(bench, "CountryList", "NL").Classes);
        Assert.DoesNotContain("open", Line(bench, "CountryList", "").Classes);
    }

    [AvaloniaFact]
    public async Task A_country_that_scrolls_into_view_is_marked_as_open()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.ExitCountry, "VN"));
        Assert.Contains("open", Line(bench, "CountryList", "VN").Classes);
        Line(bench, "CountryList", "");
        Assert.Contains("open", Line(bench, "CountryList", "VN").Classes);
    }

    [AvaloniaFact]
    public async Task Enter_in_the_search_takes_what_was_found()
    {
        await using var bench = await ShowAsync();
        var search = bench.Window.GetVisualDescendants().OfType<SearchBox>().Single(box => box.IsEffectivelyVisible);
        search.Focus();
        bench.Window.KeyTextInput("kestr");
        Stage.Press(bench.Window, PhysicalKey.Enter);
        Assert.Equal((Kestrel, null), Exit(bench));

        Page(bench).Search = "netherl";
        Page(bench).TakeFirstCommand.Execute(null);
        Assert.Equal((null, "NL"), Exit(bench));

        Page(bench).Search = "nobody has this name";
        Page(bench).TakeFirstCommand.Execute(null);
        Assert.Equal((null, "NL"), Exit(bench));
        Assert.Equal("No country and no exit relay has this name.", Page(bench).WhyNoRelays);
    }

    [AvaloniaTheory]
    [InlineData(RelayEnd.Exit, BridgeUse.Automatic, "Tor stays connected. New connections use your choice.")]
    [InlineData(RelayEnd.First, BridgeUse.Automatic, "A change reconnects Tor for a moment.")]
    [InlineData(RelayEnd.First, BridgeUse.Never, "A change reconnects Tor for a moment.")]
    [InlineData(RelayEnd.First, BridgeUse.Snowflake, "")]
    [InlineData(RelayEnd.First, BridgeUse.Own, "")]
    public async Task While_connected_the_page_says_before_a_choice_what_it_does_to_the_connection(object end, BridgeUse bridges, string hint)
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.Bridges, bridges));
        bench.Connection.OnReadRelays = _ => Task.FromResult<RelayList?>(RelayExamples.List);
        bench.Tell(Snapshots.Connected);
        Page(bench).End = end;
        Assert.Equal(hint, Page(bench).Hint);
    }

    [AvaloniaTheory]
    [InlineData(1, "This list is less than a day old. It is renewed when you are connected.")]
    [InlineData(30, "This list is 1 day old. It is renewed when you are connected.")]
    [InlineData(24 * 9, "This list is 9 days old. It is renewed when you are connected.")]
    [InlineData(-5, "This list is less than a day old. It is renewed when you are connected.")]
    public async Task Without_a_connection_the_page_says_how_old_the_list_is(int hours, string hint)
    {
        await using var bench = await ShowAsync(list: RelayExamples.List with { AsOf = Homes.Noon.AddHours(-hours) });
        Assert.Equal(hint, Page(bench).Hint);
    }

    [AvaloniaFact]
    public async Task Without_any_list_the_page_says_what_to_do_and_a_country_can_be_chosen()
    {
        await using var bench = await ShowAsync(list: RelayList.None);
        Assert.Equal(("Connect once. Then you can choose single relays here.", ""), (Page(bench).WhyNoRelays, Page(bench).Hint));
        Click(bench, "CountryList", "AT");
        Assert.Equal((null, "AT"), Exit(bench));
        Assert.Equal("Connect once. Then you can choose single relays here.", Page(bench).WhyNoRelays);
    }

    [AvaloniaFact]
    public async Task The_page_warns_of_one_fixed_relay_and_says_when_a_first_relay_does_not_count()
    {
        await using var bench = await ShowAsync();
        Assert.Equal("One fixed relay makes you easier to recognise.", Page(bench).Notice);
        Page(bench).End = RelayEnd.First;
        Assert.Equal("With a bridge, the bridge is your first relay. This choice counts only without one.", Page(bench).Notice);
    }

    [AvaloniaFact]
    public async Task A_choice_that_the_connection_does_not_take_is_said_on_this_page()
    {
        await using var bench = await ShowAsync();
        bench.Tell(Homes.Connected(isDirect: true));
        bench.Connection.WhyNot = _ => new Reason(ReasonCode.PinnedExitUnavailable);
        Click(bench, "CountryList", "AZ");
        bench.Settle();
        Assert.EndsWith("The connection goes on as before.", Page(bench).Notice, StringComparison.Ordinal);
        bench.Tell(Snapshots.Off);
        Assert.Equal("One fixed relay makes you easier to recognise.", Page(bench).Notice);
    }

    [AvaloniaFact]
    public async Task ArtiHop_takes_no_single_relay_and_no_first_one()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.Engine, TorEngineKind.ArtiHop).With(SettingsRegistry.ExitCountry, "SE"));
        Assert.Equal("ArtiHop takes a country, but no single relay.", Page(bench).WhyNoRelays);
        Assert.Equal([""], Lines(bench, "RelayList").Select(line => line.Value));
        Page(bench).End = RelayEnd.First;
        Assert.Equal("ArtiHop chooses its first relay by itself.", Page(bench).WhyNoRelays);
    }

    [AvaloniaFact]
    public async Task After_a_first_relay_that_did_not_work_the_page_shows_the_first_relays()
    {
        await using var bench = await AppBench.OpenAsync();
        bench.Tell(Homes.Failed(ReasonCode.PinnedFirstRelayUnavailable));
        bench.Window.Model.Page = PageKind.Relays;
        Assert.Equal(RelayEnd.First, Page(bench).End);
    }

    /// <summary>The list scrolls and not the page.</summary>
    [AvaloniaTheory]
    [InlineData(1000, 680)]
    [InlineData(700, 560)]
    [InlineData(420, 640)]
    public async Task Nine_thousand_relays_cost_no_more_than_those_that_can_be_seen(int width, int height)
    {
        await using var bench = await ShowAsync(list: RelayExamples.Many(9000), width: width, height: height);
        Click(bench, "CountryList", "NL");
        var list = List(bench, "RelayList");
        Assert.Equal(6001, list.ItemCount);
        Assert.InRange(list.GetRealizedContainers().Count(), 5, 40);

        list.ScrollIntoView(6000);
        Stage.Settle();
        Assert.InRange(list.GetRealizedContainers().Count(), 5, 40);
        Assert.InRange(list.FindAncestorOfType<ScrollViewer>()!.Extent.Height, 400, 900);
    }

    /// <summary>A list that is filled again throws away the line that has the focus.</summary>
    [AvaloniaFact]
    public async Task After_a_choice_in_the_middle_of_a_long_list_the_arrow_keys_go_on_from_there()
    {
        await using var bench = await ShowAsync(list: RelayExamples.Many(9000));
        Click(bench, "CountryList", "NL");
        Click(bench, "RelayList", (string)Page(bench).Relays[3000].Value!);
        Assert.Equal(Page(bench).Relays[3000].Value, Exit(bench).Relay);
        Assert.True(Line(bench, "RelayList", Exit(bench).Relay!).IsKeyboardFocusWithin);

        Stage.Press(bench.Window, PhysicalKey.ArrowDown);
        Stage.Press(bench.Window, PhysicalKey.Enter);
        Assert.Equal(Page(bench).Relays[3001].Value, Exit(bench).Relay);
    }

    [AvaloniaFact]
    public async Task A_screen_reader_hears_the_speed_and_the_fingerprint_of_a_relay()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.ExitCountry, "SE"));
        var line = Line(bench, "RelayList", Kestrel);
        Assert.Equal(("kestrel", "38\u00A0MB/s, 0F1E2D3C"), (AutomationProperties.GetName(line), AutomationProperties.GetHelpText(line)));
    }

    [AvaloniaFact]
    public async Task The_words_change_with_the_language()
    {
        await using var bench = await ShowAsync(With(SettingsRegistry.ExitCountry, "SE"));
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Language, "de"));
        bench.Settle();
        Assert.Equal("Irgendein Relay in: Schweden", Page(bench).Relays[0].Text);
        Assert.Equal(("Aktualisieren", "Austrittsrelay"), (Page(bench).RefreshText, Page(bench).Ends[0].Text));
        Assert.StartsWith("Diese Liste ist weniger als einen Tag alt.", Page(bench).Hint, StringComparison.Ordinal);
    }

    private static async Task<AppBench> ShowAsync(AppSettings? settings = null, RelayList? list = null, int width = 1000, int height = 680)
    {
        var bench = await RelayWatchTests.OpenAsync(list ?? RelayExamples.List, settings);
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Window.Model.Page = PageKind.Relays;
        bench.Settle();
        return bench;
    }

    private static AppSettings With<T>(Setting<T> setting, T value) => Stage.Settings().With(setting, value);

    private static RelaysViewModel Page(AppBench bench) => bench.Window.Model.Relays;

    private static (string? Relay, string? Country) Exit(AppBench bench) => (bench.Data.Settings.Current.Get(SettingsRegistry.ExitRelay), bench.Data.Settings.Current.Get(SettingsRegistry.ExitCountry));

    private static ChoiceList List(AppBench bench, string name) => bench.Window.GetVisualDescendants().OfType<ChoiceList>().Single(list => list.Name == name);

    private static IEnumerable<Choice> Lines(AppBench bench, string name) => List(bench, name).Items.Cast<Choice>();

    private static Control Line(AppBench bench, string name, string value)
    {
        var list = List(bench, name);
        var index = Lines(bench, name).ToList().FindIndex(line => (string)line.Value! == value);
        list.ScrollIntoView(index);
        Stage.Settle();
        return list.ContainerFromIndex(index)!;
    }

    private static void Click(AppBench bench, string name, string value)
    {
        Stage.Click(bench.Window, Line(bench, name, value));
        bench.Settle();
    }
}
