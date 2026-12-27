using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;

namespace OnionHop.App.Tests.Shell;

public sealed class MainWindowTests
{
    private const double WideMenu = 200, FoldedMenu = 48, OpenedMenu = 208;

    [AvaloniaFact]
    public async Task The_button_above_the_menu_folds_it_and_the_page_gets_the_room()
    {
        await using var bench = await ShowAsync();
        var page = Find<ScrollViewer>(bench, "PageScroll");
        Assert.Equal((WideMenu, 800), (Menu(bench).Bounds.Width, page.Bounds.Width));

        Stage.Click(bench.Window, Find<Button>(bench, "FoldButton"));
        Assert.Equal((FoldedMenu, 952), (Menu(bench).Bounds.Width, page.Bounds.Width));

        Stage.Click(bench.Window, Find<Button>(bench, "FoldButton"));
        Assert.Equal(WideMenu, Menu(bench).Bounds.Width);
    }

    /// <summary>With large letters a window of the usual size is a narrow one.</summary>
    [AvaloniaTheory]
    [InlineData(760, 100)]
    [InlineData(1000, 150)]
    public async Task In_a_narrow_window_the_menu_opens_over_the_page(double width, int textSize)
    {
        await using var bench = await ShowAsync(width, textSize);
        var page = Find<ScrollViewer>(bench, "PageScroll");
        var room = page.Bounds.Width;
        Assert.Equal(FoldedMenu, Menu(bench).Bounds.Width);

        Stage.Click(bench.Window, Find<Button>(bench, "FoldButton"));

        Assert.Equal((OpenedMenu, room), (Menu(bench).Bounds.Width, page.Bounds.Width));
    }

    [AvaloniaTheory]
    [InlineData("outside")]
    [InlineData("Escape")]
    [InlineData("a page")]
    [InlineData("the same page")]
    [InlineData("more room")]
    public async Task And_closes_again_with(string what)
    {
        await using var bench = await ShowAsync(760);
        Stage.Click(bench.Window, Find<Button>(bench, "FoldButton"));
        Assert.True(bench.Window.Model.IsMenuOver);

        if (what == "outside") Stage.Click(bench.Window, new Point(600, 300));
        else if (what == "Escape") Stage.Press(bench.Window, PhysicalKey.Escape);
        else if (what == "more room") bench.Window.Width = 1000;
        else Stage.Click(bench.Window, Find<ListBox>(bench, "PageList").ContainerFromIndex(what == "a page" ? 3 : 0)!);
        bench.Settle();

        Assert.Equal((false, what == "a page" ? PageKind.Bridges : PageKind.Home), (bench.Window.Model.IsMenuOver, bench.Window.Model.Page));
    }

    [AvaloniaFact]
    public async Task On_the_other_pages_the_foot_of_the_menu_says_the_state_and_leads_home()
    {
        await using var bench = await ShowAsync();
        var foot = Find<Button>(bench, "State");
        bench.Tell(Snapshots.Connected);
        Assert.False(foot.IsVisible);

        Stage.Press(bench.Window, PhysicalKey.Digit6, RawInputModifiers.Control);
        Assert.Equal((PageKind.Logs, true, "Connected"), (bench.Window.Model.Page, foot.IsVisible, AutomationProperties.GetName(foot)));

        bench.Tell(Snapshots.Reconnecting);
        Assert.Equal("Reconnecting", AutomationProperties.GetName(foot));
        Stage.Click(bench.Window, foot);
        Assert.Equal(PageKind.Home, bench.Window.Model.Page);
    }

    /// <summary>3.8.4: "Verbindung wird hergestellt" and others were cut off.</summary>
    [AvaloniaFact]
    public async Task No_word_of_the_menu_is_cut_off_in_any_language()
    {
        foreach (var language in Language.All)
        {
            foreach (var (width, textSize) in new[] { (1000, 100), (760, 100), (1000, 150) })
            {
                await using var bench = await ShowAsync(width, textSize, language.Code);
                bench.Window.Model.Page = PageKind.About;
                if (bench.Window.Model.IsNarrow) bench.Window.Model.FoldCommand.Execute(null);
                foreach (var state in StateWordTests.All)
                {
                    bench.Tell(state.Data.Item2);
                    var cut = Menu(bench).GetVisualDescendants().OfType<TextBlock>()
                        .Where(text => text.IsEffectivelyVisible && text.TextLayout.TextLines.Any(line => line.HasCollapsed || line.HasOverflowed))
                        .Select(text => $"{language.Code} {width} {textSize}: {text.Text}");
                    Assert.Empty(cut);
                }
            }
        }
    }

    [AvaloniaFact]
    public async Task Every_page_opens_with_Ctrl_and_its_number()
    {
        await using var bench = await ShowAsync();
        PhysicalKey[] keys = [PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4, PhysicalKey.Digit5, PhysicalKey.Digit6, PhysicalKey.NumPad7];

        foreach (var (key, page) in keys.Zip(Enum.GetValues<PageKind>()).Reverse())
        {
            Stage.Press(bench.Window, key, RawInputModifiers.Control);
            Assert.Equal((page, bench.Window.Model.Pages[(int)page].Text), (bench.Window.Model.Page, Find<TextBlock>(bench, "PageTitle").Text));
        }
    }

    [AvaloniaFact]
    public async Task Ctrl_and_Enter_connect_from_every_page()
    {
        await using var bench = await ShowAsync();
        bench.Window.Model.Page = PageKind.About;

        Stage.Press(bench.Window, PhysicalKey.Enter, RawInputModifiers.Control);

        Assert.Contains("connect", bench.Connection.Calls);
    }

    /// <summary>Whoever has just chosen something from a list has the focus on the button that opened it.</summary>
    [AvaloniaFact]
    public async Task Ctrl_and_Enter_connect_also_while_another_button_has_the_focus()
    {
        await using var bench = await ShowAsync();
        bench.Home.Choices.Open = HomeList.Exit;
        bench.Settle();
        Stage.Press(bench.Window, PhysicalKey.Escape);
        bench.Settle();
        Assert.IsType<Button>(bench.Window.FocusManager!.GetFocusedElement(), exactMatch: false);

        Stage.Press(bench.Window, PhysicalKey.Enter, RawInputModifiers.Control);

        Assert.Equal((1, HomeList.None), (bench.Connection.Calls.Count(call => call == "connect"), bench.Home.Choices.Open));
    }

    /// <summary>In 3.9 some pages could only be scrolled with the mouse.</summary>
    [AvaloniaTheory]
    [InlineData("nothing")]
    [InlineData("the menu")]
    [InlineData("a button")]
    [InlineData("a field")]
    public async Task Page_Up_and_Page_Down_scroll_the_page_wherever_the_focus_is(string focus)
    {
        await using var bench = await ShowAsync();
        var page = Find<ScrollViewer>(bench, "PageScroll");
        var field = new TextBox { Text = "one line" };
        page.Content = new StackPanel { Children = { field, new Border { Height = 5000 } } };
        bench.Settle();
        if (focus == "the menu") Find<ListBox>(bench, "PageList").ContainerFromIndex(0)!.Focus();
        if (focus == "a field") field.Focus();
        if (focus == "a button") Find<Button>(bench, "FoldButton").Focus();

        Stage.Press(bench.Window, PhysicalKey.PageDown);
        Stage.Press(bench.Window, PhysicalKey.PageDown);
        var down = page.Offset.Y;
        Stage.Press(bench.Window, PhysicalKey.PageUp);

        Assert.True(down > 600 && page.Offset.Y < down && page.Offset.Y > 0, $"{down} {page.Offset.Y}");
        Assert.Contains(page.GetVisualDescendants().OfType<Thumb>(), bar => bar is { IsEffectivelyVisible: true, Bounds: { Width: > 0, Height: > 0 } });
    }

    [AvaloniaFact]
    public async Task A_list_with_more_lines_than_room_gets_these_keys_first()
    {
        await using var bench = await ShowAsync();
        var page = Find<ScrollViewer>(bench, "PageScroll");
        var list = new ScrollViewer { Height = 200, Content = new Button { Height = 1000 } };
        page.Content = new StackPanel { Children = { list, new Border { Height = 5000 } } };
        bench.Settle();
        ((Button)list.Content).Focus();

        Stage.Press(bench.Window, PhysicalKey.PageDown);

        Assert.True(list.Offset.Y > 0 && page.Offset.Y == 0);
    }

    [AvaloniaFact]
    public async Task Its_own_buttons_are_there_only_without_the_bar_of_the_system_and_work()
    {
        await using var bench = await ShowAsync();
        var window = bench.Window;
        var buttons = window.GetVisualDescendants().OfType<CaptionButtons>().Single();
        window.HasOwnBar = false;
        Assert.False(buttons.IsVisible || window.ExtendClientAreaToDecorationsHint);

        window.HasOwnBar = true;
        bench.Settle();
        Assert.True(buttons.IsVisible && window.ExtendClientAreaToDecorationsHint);

        Stage.Click(window, Find<Button>(bench, "MaximizeButton"));
        Assert.Equal((WindowState.Maximized, "Restore the size"), (window.WindowState, AutomationProperties.GetName(Find<Button>(bench, "MaximizeButton"))));
        Stage.Click(window, Find<Button>(bench, "MaximizeButton"));
        Assert.Equal((WindowState.Normal, "Maximize"), (window.WindowState, AutomationProperties.GetName(Find<Button>(bench, "MaximizeButton"))));
        Stage.Click(window, Find<Button>(bench, "MinimizeButton"));
        Assert.Equal(WindowState.Minimized, window.WindowState);
    }

    /// <summary>#67: they were out of reach when the letters were large.</summary>
    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("fa")]
    public async Task They_keep_their_size_and_stay_in_the_corner_with_large_letters(string language)
    {
        await using var bench = await ShowAsync(760, 150, language);
        bench.Window.HasOwnBar = true;
        bench.Settle();
        var close = Find<Button>(bench, "CloseButton");
        var corner = close.TranslatePoint(default, bench.Window)!.Value;

        Assert.Equal(new Size(46, 32), close.Bounds.Size);
        Assert.Equal((language == "en" ? 760 : 0, 0), (corner.X + (language == "en" ? 46 : -46), corner.Y));
    }

    private static Border Menu(AppBench bench) => Find<Border>(bench, "Menu");

    private static T Find<T>(AppBench bench, string name) where T : Control => bench.Window.GetVisualDescendants().OfType<T>().Single(part => part.Name == name);

    private static async Task<AppBench> ShowAsync(double width = 1000, int textSize = 100, string language = "en")
    {
        var bench = await AppBench.OpenAsync(Stage.Settings(language, textSize: textSize), new(0, 0, width, 680, false));
        bench.Window.Show();
        bench.Settle();
        return bench;
    }
}
