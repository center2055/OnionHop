using System.Net;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Apps;
using OnionHop.App.Shell;
using OnionHop.App.Start;
using OnionHop.App.Tests.Apps;
using OnionHop.App.Tests.Bridges;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Controls;

/// <summary>Walks over everything there is and finds what somebody without a mouse or without eyes cannot use.</summary>
public sealed class ReachTests
{
    public static TheoryData<string, string> Pages => [.. Gallery.Pages.Select(page => (page, "en")), .. Gallery.Pages.Select(page => (page, "fa"))];

    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public void Every_control_has_a_name_a_role_and_can_be_reached_with_the_keyboard(string page, string language) =>
        Assert.Empty(ProblemsOf(Stage.Show(() => Gallery.Page(page, language), language, height: 1400)));

    [AvaloniaTheory]
    [InlineData(PageKind.Home, 1000)]
    [InlineData(PageKind.Settings, 1000)]
    [InlineData(PageKind.Relays, 1000)]
    [InlineData(PageKind.Bridges, 1000)]
    [InlineData(PageKind.Logs, 760)]
    internal async Task So_has_everything_in_the_window(PageKind page, double width)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings("de", textSize: 150), new(0, 0, width, 680, false));
        bench.Window.HasOwnBar = true;
        bench.Window.Show();
        bench.Window.Model.Page = page;
        bench.Tell(Snapshots.Connected);

        Assert.Empty(ProblemsOf(bench.Window));
    }

    /// <summary>The first page, a page of help, and Home with everything that can stand there.</summary>
    [AvaloniaTheory]
    [InlineData("new user")]
    [InlineData("from 3.x")]
    [InlineData("failed")]
    [InlineData("shared")]
    [InlineData("new bridges")]
    public async Task So_has_everything_that_Home_can_show(string what)
    {
        var first = new FirstOpening(IsNew: what == "new user", what == "from 3.x" ? Homes.Report : null);
        await using var bench = await AppBench.OpenAsync(Stage.Settings("de"), first: first);
        bench.Window.Show();
        bench.Settle();
        if (what == "failed") bench.Tell(Homes.Failed(ReasonCode.EngineMissing));
        if (what == "shared") bench.Tell(Homes.Connected() with { Ports = new LocalPorts(9050, 9080, [new IPEndPoint(IPAddress.Parse("192.0.2.7"), 9050)]) });
        if (what == "new bridges")
        {
            bench.Tell(Homes.Failed(ReasonCode.NothingAnswered));
            bench.Home.DoCommand.Execute(bench.Home.Ui.Buttons[0]);
            bench.Settle();
        }

        Assert.Empty(ProblemsOf(bench.Window));
    }

    [AvaloniaTheory]
    [InlineData("no app with Tor")]
    [InlineData("a chosen app")]
    [InlineData("an app to add")]
    [InlineData("a website that is none")]
    public async Task So_has_everything_that_Apps_can_show(string what)
    {
        var rules = what == "no app with Tor" ? AppSamples.Five[2..] : AppSamples.Five;
        await using var bench = await AppSamples.OpenAsync(Stage.Settings("de").In(CoverageMode.Apps, rules).With(SettingsRegistry.Sites, AppSamples.Sites).With(SettingsRegistry.MyCountryDirect, true));
        bench.Show(1000, 1400);
        var page = bench.Page();
        if (what == "a chosen app") page.Chosen = page.Rows[0];
        if (what == "an app to add") page.DoCommand.Execute(new AppsButton(AppsAction.Add, ""));
        if (what == "a website that is none")
        {
            page.OpenSitesCommand.Execute(null);
            var sites = Assert.IsType<SitesBox>(page.Sheet);
            sites.Typed = "no website";
            sites.AddCommand.Execute(TrafficPath.Direct);
        }

        bench.Settle();
        Assert.Empty(ProblemsOf(bench.Window));
    }

    /// <summary>What a screen reader says about a button that is only a sign.</summary>
    [AvaloniaFact]
    public async Task The_signs_in_the_window_say_what_they_do()
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings("de"));
        bench.Window.HasOwnBar = true;
        bench.Window.Show();
        Stage.Settle();

        var names = bench.Window.GetVisualDescendants().OfType<Button>().Where(button => button.Name?.EndsWith("Button", StringComparison.Ordinal) == true).ToDictionary(button => button.Name!, button => Peer(button).GetName());
        Assert.Equal("Menü, Minimieren, Maximieren, Schließen", $"{names["FoldButton"]}, {names["MinimizeButton"]}, {names["MaximizeButton"]}, {names["CloseButton"]}");
    }

    /// <summary>The button looks the same all the time, and the list beside it has no title that could be seen.</summary>
    [AvaloniaTheory]
    [InlineData(1000, true)]
    [InlineData(760, false)]
    public async Task A_screen_reader_hears_whether_the_menu_is_open_and_what_the_list_in_it_is(double width, bool isOpen)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings("de"), new(0, 0, width, 680, false));
        bench.Window.Show();
        Stage.Settle();
        var button = bench.Window.GetVisualDescendants().OfType<FoldButton>().Single();
        var menu = Assert.IsType<IExpandCollapseProvider>(Peer(button), exactMatch: false);
        var heard = new List<object?>();
        Peer(button).PropertyChanged += (_, change) => heard.Add(change.NewValue);
        var (before, after) = isOpen ? (ExpandCollapseState.Expanded, ExpandCollapseState.Collapsed) : (ExpandCollapseState.Collapsed, ExpandCollapseState.Expanded);
        Assert.Equal(before, menu.ExpandCollapseState);

        Stage.Click(bench.Window, button);
        Assert.Equal(after, menu.ExpandCollapseState);
        Assert.Equal([after], heard.OfType<ExpandCollapseState>());

        menu.Expand();
        menu.Expand();
        Assert.Equal(ExpandCollapseState.Expanded, menu.ExpandCollapseState);
        menu.Collapse();
        menu.Collapse();
        Assert.Equal(ExpandCollapseState.Collapsed, menu.ExpandCollapseState);
        Assert.Equal("Seiten", Peer(bench.Window.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "PageList")).GetName());
    }

    /// <summary>
    /// Whoever uses the keyboard has to see where they are, in light and dark. So as many points as the control has along its
    /// edges have to change clearly, which a caret alone does not do.
    /// </summary>
    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public void Every_control_shows_that_it_has_the_focus(string page, string language)
    {
        // It shows nothing. When nothing at all has the focus, a sheet takes it.
        var elsewhere = new Border { Focusable = true, IsTabStop = false };
        var stage = Stage.Show(() => new Panel { Children = { Gallery.Page(page, language), elsewhere } }, language, language == "fa" ? Theme.Light : Theme.Dark, height: 1400);
        var stops = Walk(stage);
        Assert.NotEmpty(stops);

        foreach (var stop in stops)
        {
            elsewhere.Focus();
            var before = Pictures.Bytes(stage.Picture());
            stop.Focus(NavigationMethod.Tab);
            var after = Pictures.Bytes(stage.Picture());
            var changed = 0;
            for (var point = 0; point < after.Length / 4; point++)
            {
                var (old, now) = (Pictures.Point(before, point), Pictures.Point(after, point));
                if (old != now && Pictures.Contrast(old, now) >= 3) changed++;
            }

            // A little less, because of round corners.
            Assert.True(changed >= 1.8 * (stop.Bounds.Width + stop.Bounds.Height), $"{Describe(stop)} of {stop.Bounds.Size} shows the focus with only {changed} points.");
        }
    }

    [AvaloniaFact]
    public void The_walk_finds_a_control_without_a_name_and_one_that_cannot_be_reached()
    {
        var stage = Stage.Show(() => new StackPanel
        {
            Children =
            {
                new Button { Content = new Border { Width = 20, Height = 20 } },
                new Button { Content = "Good" },
                new Button { Content = "Out of reach", IsTabStop = false },
                new Button { Content = "Not now", IsEnabled = false },
            },
        });

        Assert.Equal(["Button '' has no name", "Button 'Out of reach' cannot be reached"], ProblemsOf(stage));
    }

    private static List<string> ProblemsOf(Window window)
    {
        var reached = Walk(window);
        var used = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible && CanBeUsed(control)).ToList();
        Assert.NotEmpty(used);

        return
        [
            .. used.Where(control => !HasName(control)).Select(control => $"{Describe(control)} has no name"),
            .. used.Where(control => Peer(control).GetAutomationControlType() is AutomationControlType.Custom or AutomationControlType.None).Select(control => $"{Describe(control)} has no role"),
            .. used.Where(control => control.IsEffectivelyEnabled && !IsReached(control)).Select(control => $"{Describe(control)} cannot be reached"),
            .. NotTold(window).Select(text => $"A screen reader does not find '{text}'"),
        ];

        // A sign without a name says the kind of its drawing.
        static bool HasName(Control control) => Peer(control).GetName() is { } name && !string.IsNullOrWhiteSpace(name) && !name.StartsWith("Avalonia.", StringComparison.Ordinal);

        // Inside a list Tab goes to one line and the arrow keys to the others, so one line stands for all.
        bool IsReached(Control control) => reached.Contains(control)
            || (control.FindAncestorOfType<ListBox>() is { } list && reached.Exists(stop => stop.FindAncestorOfType<ListBox>() == list && PlaceInLine(stop) == PlaceInLine(control)))
            || control.FindAncestorOfType<CaptionButtons>() is not null;

        static int PlaceInLine(Control control) => control.FindAncestorOfType<ListBoxItem>()?.GetVisualDescendants().OfType<Control>().Where(CanBeUsed).ToList().IndexOf(control) ?? -1;
    }

    /// <summary>
    /// Narrator leaves out the texts that belong to a control, because the control is to say them itself, as its name or as help.
    /// </summary>
    private static IEnumerable<string> NotTold(Window window)
    {
        var visible = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible).ToList();
        var told = visible.Select(Peer).Where(peer => peer.IsControlElement()).SelectMany(peer => new[] { peer.GetName(), peer.GetHelpText() }).ToHashSet();
        return visible.OfType<TextBlock>().Where(block => block.GetSelfAndVisualAncestors().All(part => part.Opacity > 0)).Select(block => block.Text).Where(text => !string.IsNullOrEmpty(text) && !told.Any(words => words?.Contains(text, StringComparison.Ordinal) == true)).Distinct()!;
    }

    /// <summary>What reacts to the mouse. A relay that opens nothing is only a text.</summary>
    private static bool CanBeUsed(Control control) => control switch
    {
        Button button => Peer(button).GetAutomationControlType() != AutomationControlType.Text && button.TemplatedParent is not (ScrollBar or ComboBox),
        TextBox or ListBoxItem or ComboBox => true,
        ListBox => false,
        _ => control.Focusable,
    };

    /// <summary>Goes through the window with Tab until it begins again, and to the end of a line with the arrow keys.</summary>
    private static List<Control> Walk(Window window)
    {
        var stops = new List<Control>();
        window.FocusManager!.Focus(null);
        for (var i = 0; i < 200; i++)
        {
            Stage.Press(window, PhysicalKey.Tab);
            if (window.FocusManager.GetFocusedElement() is not Control now || stops.Contains(now)) break;
            stops.Add(now);
            while (now.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null)
            {
                Stage.Press(window, window.FlowDirection == FlowDirection.LeftToRight ? PhysicalKey.ArrowRight : PhysicalKey.ArrowLeft);
                if (window.FocusManager.GetFocusedElement() is not Control next || stops.Contains(next)) break;
                stops.Add(now = next);
            }
        }

        return stops;
    }

    private static AutomationPeer Peer(Control control) => ControlAutomationPeer.CreatePeerForElement(control);

    private static string Describe(Control control) => $"{control.GetType().Name} '{Peer(control).GetName()}'";
}
