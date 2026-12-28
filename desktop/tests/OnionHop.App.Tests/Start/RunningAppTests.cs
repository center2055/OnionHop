using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Settings;
using OnionHop.Tests;

namespace OnionHop.App.Tests.Start;

public sealed class RunningAppTests
{
    [AvaloniaFact]
    public async Task Closing_hides_the_window_and_the_connection_goes_on()
    {
        await using var bench = await OpenAsync();

        bench.Window.Close();
        bench.Settle();

        Assert.Equal((false, false), (bench.Window.IsVisible, bench.HasLeft));
        Assert.DoesNotContain("undo", bench.Connection.Calls);
    }

    /// <summary>Whoever says no at the end of the session keeps the computer from shutting down.</summary>
    [AvaloniaTheory]
    [InlineData(WindowCloseReason.WindowClosing, true)]
    [InlineData(WindowCloseReason.OSShutdown, false)]
    [InlineData(WindowCloseReason.ApplicationShutdown, false)]
    public async Task Only_a_click_can_be_answered_with_the_tray(WindowCloseReason reason, bool isKept)
    {
        await using var bench = await OpenAsync();

        // What the system calls. Avalonia has no other way to say why a window is closed.
        var system = typeof(TopLevel).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(bench.Window)!;
        var ask = (Func<WindowCloseReason, bool>)system.GetType().GetProperty("Closing")!.GetValue(system)!;

        Assert.Equal(isKept, ask(reason));
    }

    /// <summary>GNOME shows no tray without an extension. A hidden window could never be found again there.</summary>
    [AvaloniaFact]
    public async Task Where_no_tray_is_closing_only_makes_the_window_small()
    {
        await using var bench = await OpenAsync();
        bench.HasTray = false;

        bench.Window.Close();
        bench.Settle();

        Assert.Equal((true, WindowState.Minimized), (bench.Window.IsVisible, bench.Window.WindowState));
    }

    /// <summary>3.8.2: a window that is frozen for seconds looks like a crash, and people kill it before everything is undone.</summary>
    [AvaloniaFact]
    public async Task A_disconnect_that_takes_long_does_not_freeze_the_window()
    {
        await using var bench = await OpenAsync(Settings().With(SettingsRegistry.CloseToTray, false));
        bench.Tell(Snapshots.Connected);
        var undoing = new TaskCompletionSource();
        bench.Connection.Undoing = undoing.Task;

        Stage.Press(bench.Window, PhysicalKey.Enter, RawInputModifiers.Control);
        bench.Tell(Snapshots.Disconnecting);
        AssertItMoves();

        // The same while the program ends.
        bench.Window.Close();
        bench.Settle();
        Assert.Equal((true, false), (bench.Window.IsVisible, bench.HasLeft));
        AssertItMoves();

        undoing.SetResult();
        await bench.Ending.RunAsync();
        bench.Settle();
        Assert.True(bench.HasLeft);

        void AssertItMoves()
        {
            var before = Pictures.Bytes(bench.Picture());
            bench.Window.Model.FoldCommand.Execute(null);
            Assert.False(before.AsSpan().SequenceEqual(Pictures.Bytes(bench.Picture())));
            Assert.Equal("Disconnecting", bench.Window.Model.StateText);
        }
    }

    [AvaloniaTheory]
    [InlineData("hidden")]
    [InlineData("minimized")]
    [InlineData("open")]
    [InlineData("never shown")]
    public async Task A_second_start_shows_the_window(string before)
    {
        await using var bench = await OpenAsync(isInTray: before == "never shown");
        if (before == "hidden") bench.Window.Close();
        if (before == "minimized") bench.Window.WindowState = WindowState.Minimized;
        bench.Settle();

        await Task.Run(() => bench.App.Take("show"), TestContext.Current.CancellationToken);
        bench.Settle();

        Assert.Equal((true, WindowState.Normal), (bench.Window.IsVisible, bench.Window.WindowState));
    }

    /// <summary>It was on the second screen when it went to the tray, and then that screen was unplugged.</summary>
    [AvaloniaFact]
    public async Task From_the_tray_it_comes_back_on_a_screen_that_is_there()
    {
        await using var bench = await OpenAsync();
        bench.Window.Position = new PixelPoint(9000, 300);
        (bench.Window.Width, bench.Window.Height) = (900, 650);
        bench.Settle();
        bench.Window.Close();
        bench.Settle();
        Assert.False(bench.Window.IsVisible);

        await bench.App.Take("show");
        bench.Settle();

        var place = new PixelRect(bench.Window.Position, new PixelSize(900, 650));
        Assert.True(bench.Window.IsVisible);
        Assert.True(bench.Window.Screens.Primary!.WorkingArea.Contains(place), $"{place}");
    }

    /// <summary>Windows itself puts a window a few points outside when somebody drags it to the side.</summary>
    [AvaloniaFact]
    public async Task From_the_tray_it_comes_back_where_it_was()
    {
        await using var bench = await OpenAsync();
        bench.Window.Position = new PixelPoint(-7, 100);
        bench.Settle();
        bench.Window.Close();
        await bench.App.Take("show");
        bench.Settle();

        Assert.Equal(new PixelPoint(-7, 100), bench.Window.Position);
    }

    [AvaloniaFact]
    public async Task The_installer_can_end_it_and_nonsense_does_nothing()
    {
        await using var bench = await OpenAsync();
        var heard = bench.App.Take("format c:");
        Assert.False(heard.IsCompleted, "The window has not heard it yet.");
        bench.Settle();
        Assert.True(heard.IsCompleted);
        Assert.DoesNotContain("undo", bench.Connection.Calls);

        _ = bench.App.Take("shutdown");
        bench.Settle();
        await bench.Ending.RunAsync();
        bench.Settle();

        Assert.Equal((true, "undone"), (bench.HasLeft, bench.Connection.Calls[^1]));
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_start_in_the_tray_shows_no_window_only_where_a_tray_is(bool hasTray, bool isVisible)
    {
        await using var bench = await AppBench.OpenAsync(Settings());
        bench.HasTray = hasTray;

        await bench.App.OpenAsync(isInTray: true);
        bench.Settle();

        Assert.Equal(isVisible, bench.Window.IsVisible);
        if (isVisible) Assert.Equal(WindowState.Minimized, bench.Window.WindowState);
    }

    /// <summary>A proxy left by a crash would make every try fail.</summary>
    [AvaloniaFact]
    public async Task It_cleans_up_first_and_connects_then()
    {
        await using var bench = await OpenAsync(Settings().With(SettingsRegistry.ConnectAtStart, true));

        Assert.Equal(["clean up", "connect"], bench.Connection.Calls);
        Assert.Equal(["repair Off"], bench.AutoStart);
    }

    /// <summary>For example when the user signs out right after the start. An error here would be a crash with a report.</summary>
    [AvaloniaFact]
    public async Task Once_it_ends_neither_its_start_nor_a_click_connects_any_more()
    {
        await using var bench = await AppBench.OpenAsync(Settings().With(SettingsRegistry.ConnectAtStart, true));
        var cleaning = new TaskCompletionSource();
        bench.Connection.CleaningUp = cleaning.Task;
        var opening = bench.App.OpenAsync(isInTray: false);

        await bench.Ending.RunAsync();
        cleaning.SetResult();
        await opening.InTimeAsync();
        await bench.Home.PressCommand.ExecuteAsync(null);

        Assert.Equal(["clean up", "undo", "undone"], bench.Connection.Calls);
    }

    /// <summary>Nobody knows then how the user wants to connect. Without their bridges it could tell the wrong people about Tor.</summary>
    [AvaloniaFact]
    public async Task With_a_file_that_cannot_be_read_it_does_not_connect_by_itself()
    {
        await using var bench = await AppBench.OpenAsync(Settings().With(SettingsRegistry.ConnectAtStart, true), heldFile: "bridges.json");
        await bench.App.OpenAsync(isInTray: false);
        Assert.Equal(["clean up"], bench.Connection.Calls);

        // Also from the tray and from another page: the question stands on Home.
        bench.Window.Model.Page = PageKind.Logs;
        await bench.Home.PressCommand.ExecuteAsync(null);
        Assert.Equal(["clean up"], bench.Connection.Calls);
        Assert.Equal((PageKind.Home, "OnionHop cannot read your settings"), (bench.Window.Model.Page, bench.Home.Ui.Headline));

        await bench.Home.DoCommand.ExecuteAsync(Assert.Single(bench.Home.Ui.Buttons));
        Assert.Equal(["clean up", "connect"], bench.Connection.Calls);
    }

    [AvaloniaFact]
    public async Task Without_that_setting_it_connects_only_when_somebody_asks()
    {
        await using var bench = await OpenAsync();
        Assert.Equal(["clean up"], bench.Connection.Calls);

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.ConnectAtStart, true));
        Assert.Equal(["clean up"], bench.Connection.Calls);
    }

    [AvaloniaFact]
    public async Task Settings_that_cannot_work_right_now_are_seen_as_a_failure()
    {
        await using var bench = await OpenAsync(Settings().With(SettingsRegistry.ShareLan, true).With(SettingsRegistry.ShareInterface, "eth7"));

        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Settle();

        Assert.DoesNotContain("connect", bench.Connection.Calls);
        Assert.Equal("Could not connect", bench.Window.Model.StateText);
    }

    [AvaloniaFact]
    public async Task Only_a_new_choice_changes_the_start_with_the_computer()
    {
        await using var bench = await OpenAsync();
        bench.AutoStart.Clear();

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.TextSize, 125));
        bench.Settle();
        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.StartWithComputer, StartWithComputer.Tray));
        bench.Settle();
        await bench.Ending.RunAsync();

        Assert.Equal(["Tray"], bench.AutoStart);
    }

    /// <summary>#99: on Linux some desktops leave a window without any buttons.</summary>
    [AvaloniaFact]
    public async Task Only_Windows_gets_the_bar_of_the_app_and_only_if_it_is_wanted()
    {
        await using var bench = await OpenAsync();
        Assert.Equal(OperatingSystem.IsWindows(), bench.Window.HasOwnBar);

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.SystemTitleBar, true));
        bench.Settle();
        Assert.False(bench.Window.HasOwnBar);
    }

    /// <summary>#67: with the bar of the system the window is larger than its page, and its lower end was below the screen.</summary>
    [AvaloniaFact]
    public async Task A_window_as_large_as_the_screen_leaves_room_for_the_bar_of_the_system()
    {
        await using var bench = await AppBench.OpenAsync(Settings().With(SettingsRegistry.SystemTitleBar, true), new WindowPlace(0, 0, 9000, 9000, false));

        var free = bench.Window.Screens.Primary!.WorkingArea;
        Assert.Equal(new Size(free.Width - 16, free.Height - 40), new Size(bench.Window.Width, bench.Window.Height));
    }

    /// <summary>In memory there is no bar, so this was seen only on a real Windows: two rows of buttons, one half cut off.</summary>
    [AvaloniaFact]
    public async Task Avalonia_has_no_time_to_add_buttons_beside_ours()
    {
        await using var bench = await OpenAsync();
        var looks = new List<bool>();
        bench.Window.HasOwnBar = false;
        bench.Window.PropertyChanged += (_, change) =>
        {
            if (change.Property == Window.ExtendClientAreaToDecorationsHintProperty) looks.Add(bench.Window.WindowDecorationsTheme is not null);
        };

        bench.Window.HasOwnBar = true;
        bench.Window.HasOwnBar = false;

        Assert.Equal([true, true], looks);
    }

    [AvaloniaFact]
    public async Task The_place_of_the_window_is_remembered_and_that_it_was_full_too()
    {
        await using var bench = await OpenAsync();
        bench.Window.Position = new PixelPoint(120, 90);
        (bench.Window.Width, bench.Window.Height) = (900, 650);
        bench.Settle();
        Assert.Equal(new WindowPlace(120, 90, 900, 650, false), bench.Window.Place);

        // In this order the news comes from Windows.
        bench.Window.Position = new PixelPoint(0, 0);
        (bench.Window.Width, bench.Window.Height) = (1920, 1040);
        bench.Window.WindowState = WindowState.Maximized;
        bench.Settle();
        Assert.Equal(new WindowPlace(120, 90, 900, 650, true), bench.Window.Place);
        bench.Window.WindowState = WindowState.Minimized;
        bench.Settle();
        await bench.Ending.RunAsync();

        Assert.Equal(new WindowPlace(120, 90, 900, 650, true), await bench.ReadPlaceAsync());
    }

    /// <summary>3.x always started with it open. The first window stays open here: it has to be saved at once and not at the end.</summary>
    [AvaloniaFact]
    public async Task A_folded_menu_is_still_folded_after_the_next_start()
    {
        await using var bench = await OpenAsync();
        bench.Window.Model.FoldCommand.Execute(null);

        await using var next = await AppBench.OpenAsync(place: await bench.ReadPlaceAsync());
        Assert.True(next.Window.Model.IsMenuFolded);
        next.Window.Show();
        next.Settle();
        next.Window.Model.FoldCommand.Execute(null);

        await using var last = await AppBench.OpenAsync(place: await next.ReadPlaceAsync());
        Assert.False(last.Window.Model.IsMenuFolded);
    }

    /// <summary>There the same button only opens the menu over the page for a moment.</summary>
    [AvaloniaFact]
    public async Task A_narrow_window_changes_nothing_about_the_menu_of_a_wide_one()
    {
        await using var bench = await AppBench.OpenAsync(place: new WindowPlace(0, 0, 760, 600, false) { MenuFolded = true });
        bench.Window.Show();
        bench.Settle();
        bench.Window.Model.FoldCommand.Execute(null);
        bench.Window.Model.FoldCommand.Execute(null);
        bench.Window.Width = 1000;
        bench.Settle();
        Assert.True(bench.Window.Model.IsMenuFolded);

        bench.Window.Model.FoldCommand.Execute(null);
        bench.Window.Width = 760;
        bench.Settle();
        Assert.True(bench.Window.Model.IsMenuFolded);
        Assert.Equal((760, false), (bench.Window.Place!.Width, bench.Window.Place.MenuFolded));
    }

    private static AppSettings Settings() => Stage.Settings().With(SettingsRegistry.CloseToTray, true);

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null, bool isInTray = false)
    {
        var bench = await AppBench.OpenAsync(settings ?? Settings());
        await bench.App.OpenAsync(isInTray);
        bench.Settle();
        return bench;
    }
}
