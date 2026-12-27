using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Settings;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Relays;
using OnionHop.App.Tests.Settings;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Home;

/// <summary>The three fields of Home and what they open, with a mouse and without one.</summary>
public sealed class HomeChoicesTests
{
    [AvaloniaFact]
    public async Task With_the_keyboard_a_list_opens_chooses_and_leads_back_to_its_field()
    {
        await using var bench = await OpenAsync();
        var field = Field(bench, "ModeField");
        field.Focus(NavigationMethod.Tab);

        Stage.Press(bench.Window, PhysicalKey.Enter);
        bench.Settle();
        Assert.Equal((true, "Only your browser"), (bench.Home.Choices.IsModeOpen, Focused(bench)));

        Stage.Press(bench.Window, PhysicalKey.ArrowDown);
        Stage.Press(bench.Window, PhysicalKey.Enter);
        bench.Settle();
        Assert.Equal((false, CoverageMode.Apps), (bench.Home.Choices.IsModeOpen, Settings(bench).Get(SettingsRegistry.Coverage)));
        Assert.True(field.IsFocused);
    }

    [AvaloniaFact]
    public async Task Escape_closes_a_list_and_changes_nothing()
    {
        await using var bench = await OpenAsync();
        var before = Settings(bench);
        bench.Home.Choices.Open = HomeList.Way;
        bench.Settle();
        Assert.Equal("Smart Connect", Focused(bench));

        Stage.Press(bench.Window, PhysicalKey.ArrowDown);
        Stage.Press(bench.Window, PhysicalKey.Escape);
        bench.Settle();

        Assert.False(bench.Home.Choices.IsWayOpen);
        Assert.Equal(before, Settings(bench));
        Assert.True(Field(bench, "WayField").IsFocused);
    }

    /// <summary>The page Relays counts them in the list that Tor has told, and both have to say the same.</summary>
    [AvaloniaFact]
    public async Task The_numbers_of_exit_relays_are_those_of_the_newest_list()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.ExitCountry, "AX"));
        bench.Settings.IsOpen = true;
        bench.Settle();
        bench.Home.Choices.Open = HomeList.Exit;
        bench.Settle();
        bench.Home.Choices.Open = HomeList.None;

        bench.Data.Relays.Update(_ => RelayExamples.List);
        bench.Home.Choices.Open = HomeList.Exit;
        bench.Settle();

        var list = bench.Window.GetVisualDescendants().OfType<ChoiceList>().Single(list => list.ItemsSource is IEnumerable<Choice> all && all.Any(choice => choice.Text == "Sweden"));
        Assert.Equal("164", ((IEnumerable<Choice>)list.ItemsSource!).Single(choice => choice.Text == "Sweden").Aside);

        // The chosen one has no exit any more, and the row in the settings still shows it.
        var row = (ListRow)Rows.Get(bench, RowId.ExitCountry);
        Assert.Contains(row.Ui.Choices, choice => (choice.Text, choice.Aside) == ("Åland Islands", null));
    }

    [AvaloniaFact]
    public async Task A_country_is_found_by_typing_and_taken_with_Enter()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.ExitRelay, new string('A', 40)));
        Assert.Null(bench.Home.Choices.Exit);
        bench.Home.Choices.Open = HomeList.Exit;
        bench.Settle();

        bench.Window.KeyTextInput("swed");
        bench.Settle();
        Assert.Equal(["Sweden"], bench.Home.Choices.Exits.Select(exit => exit.Text));
        Stage.Press(bench.Window, PhysicalKey.Enter);
        bench.Settle();

        // The one relay that was chosen before is given up, or it would still count.
        Assert.Equal(("SE", null), (Settings(bench).Get(SettingsRegistry.ExitCountry), Settings(bench).Get(SettingsRegistry.ExitRelay)));
        Assert.False(bench.Home.Choices.IsExitOpen);

        bench.Home.Choices.Open = HomeList.Exit;
        Assert.Equal("", bench.Home.Choices.Search);
        bench.Home.Choices.Search = "nowhere";
        Assert.True(bench.Home.Choices.HasNoHit);
        bench.Home.Choices.TakeFirstCommand.Execute(null);
        Assert.Equal("SE", Settings(bench).Get(SettingsRegistry.ExitCountry));

        bench.Home.Choices.Exit = "";
        Assert.Null(Settings(bench).Get(SettingsRegistry.ExitCountry));
    }

    /// <summary>The kinds of bridges appear below the line "Only one kind". A list that closes there would hide them again.</summary>
    [AvaloniaFact]
    public async Task The_kinds_of_bridges_stay_to_be_seen_and_the_last_one_is_kept()
    {
        await using var bench = await OpenAsync();
        var choices = bench.Home.Choices;
        Assert.False(choices.HasKinds);

        choices.Open = HomeList.Way;
        choices.Way = BridgeUse.WebTunnel;
        choices.CloseCommand.Execute(null);
        bench.Settle();
        Assert.Equal((true, true), (choices.HasKinds, choices.IsWayOpen));

        choices.Way = BridgeUse.Never;
        choices.CloseCommand.Execute(null);
        bench.Settle();
        Assert.Equal((false, false, BridgeUse.Never), (choices.HasKinds, choices.IsWayOpen, Settings(bench).Get(SettingsRegistry.Bridges)));
        Assert.Contains(choices.Ways, way => Equals(way.Value, BridgeUse.WebTunnel));
    }

    [AvaloniaFact]
    public async Task Only_a_connection_can_be_interrupted_by_another_way()
    {
        await using var bench = await OpenAsync();
        Assert.False(bench.Home.Choices.IsWayUsed);

        bench.Tell(Homes.Connected());
        bench.Home.Choices.Open = HomeList.Way;
        bench.Settle();
        Assert.Equal("A change reconnects Tor for a moment.", Assert.Single(bench.Window.GetVisualDescendants().OfType<Notice>(), notice => notice.IsEffectivelyVisible).Text);

        bench.Tell(Snapshots.Failed);
        Assert.False(bench.Home.Choices.IsWayUsed);
    }

    [AvaloniaTheory]
    [InlineData(1, nameof(HomeList.Way))]
    [InlineData(2, nameof(HomeList.None))]
    [InlineData(3, nameof(HomeList.Exit))]
    public async Task A_click_on_a_relay_opens_what_decides_about_it(int place, string list)
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        var box = bench.Window.GetVisualDescendants().OfType<Button>().Single(button => button.DataContext is RelayBox known && known.Place == place);

        Stage.Click(bench.Window, box);

        Assert.Equal(list, $"{bench.Home.Choices.Open}");
    }

    /// <summary>The list belongs to a field further down, so the frame around what the keys act on goes from the box to the list and to that field.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_whoever_opens_a_list_with_the_keyboard_has_a_frame_to_follow(bool withKeyboard)
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        var box = bench.Window.GetVisualDescendants().OfType<Button>().Single(button => button.DataContext is RelayBox { Place: 1 });

        if (withKeyboard)
        {
            box.Focus(NavigationMethod.Tab);
            Stage.Press(bench.Window, PhysicalKey.Enter);
        }
        else
        {
            Stage.Click(bench.Window, box);
        }

        bench.Settle();
        Assert.Equal(("Smart Connect", withKeyboard), (Focused(bench), HasFrame()));

        Stage.Press(bench.Window, PhysicalKey.Escape);
        bench.Settle();
        Assert.Equal((true, withKeyboard), (Field(bench, "WayField").IsFocused, HasFrame()));

        bool HasFrame() => ((StyledElement)bench.Window.FocusManager!.GetFocusedElement()!).Classes.Contains(":focus-visible");
    }

    private static AppSettings Settings(AppBench bench) => bench.Data.Settings.Current;

    private static string? Focused(AppBench bench) => ((bench.Window.FocusManager!.GetFocusedElement() as ListBoxItem)?.Content as Choice)?.Text;

    private static Button Field(AppBench bench, string name) =>
        bench.Window.GetVisualDescendants().OfType<PickField>().Single(field => field.Name == name).GetVisualDescendants().OfType<Button>().First();

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null)
    {
        var bench = await AppBench.OpenAsync(settings);
        await bench.App.OpenAsync(isInTray: false);
        bench.Settle();
        return bench;
    }
}
