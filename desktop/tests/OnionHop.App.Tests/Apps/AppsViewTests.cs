using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using OnionHop.App.Apps;
using OnionHop.App.Controls;
using OnionHop.App.Tests.Bridges;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Apps;

/// <summary>What only the drawn page can show: the mouse, the keys, the places of the parts.</summary>
public sealed class AppsViewTests
{
    [AvaloniaFact]
    public async Task A_click_on_a_way_marks_it_and_does_not_choose_the_line()
    {
        await using var bench = await ShownAsync();

        foreach (var way in (TrafficPath[])[TrafficPath.Blocked, TrafficPath.Tor, TrafficPath.Blocked, TrafficPath.Direct])
        {
            Stage.Click(bench.Window, Ways(bench, line: 0)[(int)way]);
            bench.Settle();
            Assert.Equal(way, bench.Data.Settings.Current.Get(SettingsRegistry.Apps)[0].Path);
            Assert.Equal([way == TrafficPath.Tor, way == TrafficPath.Direct, way == TrafficPath.Blocked], Ways(bench, line: 0).Select(button => button.IsChecked == true));
        }

        Assert.Null(bench.Apps.Chosen);
    }

    [AvaloniaFact]
    public async Task The_keys_go_through_the_lines_and_the_ways_and_remove_a_rule()
    {
        await using var bench = await ShownAsync();
        Stage.Click(bench.Window, Lines(bench)[0]);
        Assert.Equal("Firefox", bench.Apps.Chosen!.Ui.Name);

        Stage.Press(bench.Window, PhysicalKey.ArrowDown);
        Assert.Equal("Telegram", bench.Apps.Chosen!.Ui.Name);

        Stage.Press(bench.Window, PhysicalKey.ArrowRight);
        Stage.Press(bench.Window, PhysicalKey.ArrowRight);
        Stage.Press(bench.Window, PhysicalKey.ArrowRight);
        Stage.Press(bench.Window, PhysicalKey.Space);
        bench.Settle();
        Assert.Equal(TrafficPath.Blocked, bench.Data.Settings.Current.Get(SettingsRegistry.Apps)[1].Path);

        Stage.Press(bench.Window, PhysicalKey.Delete);
        bench.Settle();
        Assert.Equal(["Firefox", "Steam", "old game", "updater"], bench.Apps.Rows.Select(row => row.Ui.Name));

        Stage.Click(bench.Window, Lines(bench)[0]);
        Stage.Press(bench.Window, PhysicalKey.Escape);
        Assert.Null(bench.Apps.Chosen);
    }

    [AvaloniaFact]
    public async Task The_line_for_everything_else_cannot_be_changed()
    {
        await using var bench = await ShownAsync();
        var buttons = Visible<WayButton>(bench).Where(button => button.FindAncestorOfType<Table>() is null).ToList();

        Assert.Equal(3, buttons.Count);
        Assert.All(buttons, button => Assert.False(button.IsEffectivelyEnabled));
    }

    [AvaloniaFact]
    public async Task An_app_is_added_with_the_keyboard_alone()
    {
        await using var bench = await ShownAsync();
        Stage.Click(bench.Window, ButtonWith(bench, "Add an app"));
        bench.Settle();

        // The field has the keyboard at once.
        bench.Window.KeyTextInput("sig");
        Stage.Press(bench.Window, PhysicalKey.Enter);
        bench.Settle();

        Assert.Equal(("Signal", true), (bench.Apps.Rows[0].Ui.Name, bench.Apps.IsUsual));
    }

    [AvaloniaFact]
    public async Task Websites_are_removed_with_the_keyboard_alone_and_it_stays_in_the_list()
    {
        await using var bench = await ShownAsync();
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Sites, AppSamples.Sites));
        bench.Apps.OpenSitesCommand.Execute(null);
        bench.Settle();
        Lines(bench)[0].Focus(NavigationMethod.Tab);

        foreach (var left in (int[])[3, 2])
        {
            foreach (var key in (PhysicalKey[])[PhysicalKey.ArrowRight, PhysicalKey.ArrowRight, PhysicalKey.ArrowRight, PhysicalKey.Space]) Stage.Press(bench.Window, key);
            bench.Settle();
            Assert.Equal(left, bench.Data.Settings.Current.Get(SettingsRegistry.Sites).Length);
            Assert.Same(Lines(bench)[0], bench.Window.FocusManager!.GetFocusedElement());
        }
    }

    [AvaloniaFact]
    public async Task Escape_closes_a_sheet_and_changes_nothing()
    {
        await using var bench = await ShownAsync();
        Stage.Click(bench.Window, ButtonWith(bench, "Add an app"));
        bench.Settle();
        Stage.Press(bench.Window, PhysicalKey.Escape);
        bench.Settle();

        Assert.True(bench.Apps.IsUsual);
        Assert.Equal(AppSamples.Five.AsEnumerable(), bench.Data.Settings.Current.Get(SettingsRegistry.Apps));
    }

    [AvaloniaFact]
    public async Task Every_way_has_a_name_with_its_program_for_a_screen_reader()
    {
        await using var bench = await ShownAsync();

        Assert.Equal(["Firefox: Tor", "Firefox: Direct", "Firefox: Blocked"], Ways(bench, line: 0).Select(AutomationProperties.GetName));
    }

    /// <summary>It does not click. What comes with Avalonia only marks the button then, and the page would show what does not count.</summary>
    [AvaloniaFact]
    public async Task A_screen_reader_that_chooses_a_way_changes_the_rule()
    {
        await using var bench = await ShownAsync();

        var peer = Assert.IsAssignableFrom<ISelectionItemProvider>(ControlAutomationPeer.CreatePeerForElement(Ways(bench, line: 0)[(int)TrafficPath.Blocked]));
        Assert.False(peer.IsSelected);
        peer.Select();
        bench.Settle();

        Assert.Equal(TrafficPath.Blocked, bench.Data.Settings.Current.Get(SettingsRegistry.Apps)[0].Path);
        Assert.True(peer.IsSelected);
        Assert.Equal([false, false, true], Ways(bench, line: 0).Select(button => button.IsChecked == true));
    }

    [AvaloniaFact]
    public async Task What_is_set_to_Tor_is_green_only_while_it_goes_through_Tor()
    {
        await using var bench = await ShownAsync();
        Assert.DoesNotContain(Ways(bench, line: 0), button => button.Classes.Contains("live"));

        bench.Tell(AppSamples.Connected(bench.Data.Settings.Current));
        Assert.Contains("live", Ways(bench, line: 0)[0].Classes);
    }

    [AvaloniaFact]
    public async Task A_program_that_another_rule_leads_past_Tor_is_not_green()
    {
        await using var bench = await ShownAsync();
        bench.Data.Settings.Update(now => now.WithRule(new AppRule(new AppMatcher(MatchKind.Name, "firefox.exe"), TrafficPath.Direct)));
        bench.Settle();
        bench.Tell(AppSamples.Connected(bench.Data.Settings.Current));

        var (firefox, telegram) = (Ways(bench, line: 1)[0], Ways(bench, line: 2)[0]);
        Assert.Equal((true, true), (firefox.IsChecked, telegram.IsChecked));
        Assert.NotEqual(telegram.Foreground, firefox.Foreground);
    }

    [AvaloniaTheory]
    [InlineData("en", 100, 760, 560)]
    [InlineData("de", 150, 760, 1300)]
    [InlineData("fa", 150, 1000, 900)]
    public async Task Nothing_is_wider_than_the_page_and_the_ways_stand_below_their_names(string language, int textSize, int width, int height)
    {
        await using var bench = await ShownAsync(Stage.Settings(language, textSize: textSize).In(CoverageMode.Apps, AppSamples.Many(PlanCheck.MaxEntries)), width, height);
        var heads = Visible<TextBlock>(bench).Where(text => text.Classes.Contains("wayName")).Select(text => Middle(text, bench)).ToList();
        var ways = Ways(bench, line: 0).Select(button => Middle(button, bench)).ToList();

        Assert.Equal(3, heads.Count);
        Assert.All(heads.Zip(ways), pair => Assert.InRange(pair.First - pair.Second, -1, 1));
        Assert.All(Visible<Button>(bench).Where(button => button.FindAncestorOfType<AppsView>() is not null), button => Assert.InRange(button.TranslatePoint(new Point(button.Bounds.Width, 0), bench.Window)!.Value.X, 0, width));
    }

    [AvaloniaFact]
    public async Task Two_hundred_programs_draw_only_the_lines_in_sight()
    {
        await using var bench = await ShownAsync(Stage.Settings().In(CoverageMode.Apps, AppSamples.Many(PlanCheck.MaxEntries)));

        Assert.Equal(PlanCheck.MaxEntries, bench.Apps.Rows.Count);
        Assert.InRange(Lines(bench).Count, 1, 20);
    }

    private static async Task<AppBench> ShownAsync(AppSettings? settings = null, int width = 1000, int height = 680)
    {
        var bench = await AppSamples.OpenAsync(settings);
        bench.Show(width, height);
        bench.Page();
        return bench;
    }

    private static double Middle(Control part, AppBench bench) => part.TranslatePoint(new Point(part.Bounds.Width / 2, 0), bench.Window)!.Value.X;

    private static IEnumerable<T> Visible<T>(AppBench bench)
        where T : Control => bench.Window.GetVisualDescendants().OfType<T>().Where(part => part.IsEffectivelyVisible);

    private static Button ButtonWith(AppBench bench, string text) => Visible<Button>(bench).Single(button => button.Content is string content && content == text);

    private static List<ListBoxItem> Lines(AppBench bench) => [.. Visible<ListBoxItem>(bench).Where(item => item.FindAncestorOfType<Table>() is not null).OrderBy(item => item.TranslatePoint(default, bench.Window)!.Value.Y)];

    /// <summary>In the order of <see cref="TrafficPath"/>.</summary>
    private static List<WayButton> Ways(AppBench bench, int line)
    {
        List<WayButton> buttons = [.. Lines(bench)[line].GetVisualDescendants().OfType<WayButton>()];
        return [.. buttons.OrderBy(button => (int)(TrafficPath)button.CommandParameter!)];
    }
}
