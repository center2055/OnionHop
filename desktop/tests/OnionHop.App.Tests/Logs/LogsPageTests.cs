using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OnionHop.App.Home;
using OnionHop.App.Logs;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Log;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Logs;

/// <summary>What happens when somebody uses the page Logs.</summary>
public sealed class LogsPageTests
{
    [AvaloniaFact]
    public async Task New_lines_come_in_heaps_and_stand_at_the_end()
    {
        await using var bench = await ShowAsync();
        Assert.Equal("Nothing has happened yet.", Page(bench).WhyNone);
        Write(bench, 1, 3);
        Assert.Empty(Page(bench).Lines);
        Wait(bench);
        Assert.Equal(["Line 1", "Line 2", "Line 3"], Shown(bench));
        Assert.Null(Page(bench).WhyNone);
    }

    /// <summary>In 3.7.7 a long log made the window slow. The page does not even grow with it.</summary>
    [AvaloniaTheory]
    [InlineData(1000, 680)]
    [InlineData(420, 640)]
    public async Task Twenty_thousand_lines_cost_no_more_than_those_that_can_be_seen(int width, int height)
    {
        await using var bench = await ShowAsync(width: width, height: height);
        Write(bench, 1, 20_000);
        Wait(bench);
        var list = List(bench);
        Assert.Equal(20_000, list.ItemCount);
        Assert.InRange(list.GetRealizedContainers().Count(), 5, 40);
        Assert.InRange(list.FindAncestorOfType<ScrollViewer>()!.Extent.Height, 400, 900);
        Assert.True(IsAtEnd(bench));

        // A heap is added to them, and nothing is made again.
        var before = Page(bench).Lines;
        Write(bench, 20_001, 20_100);
        Wait(bench);
        Assert.Same(before, Page(bench).Lines);
        Assert.True(IsAtEnd(bench));
        Assert.InRange(list.GetRealizedContainers().Count(), 5, 40);
    }

    [AvaloniaFact]
    public async Task The_page_forgets_the_oldest_lines_together_with_the_log()
    {
        await using var bench = await ShowAsync();
        Write(bench, 1, LogBook.Most);
        Wait(bench);
        Write(bench, LogBook.Most + 1, LogBook.Most + 1);
        Wait(bench);
        Assert.Equal((bench.Book.After(0).Length, bench.Book.Oldest), (Page(bench).Lines.Count, Page(bench).Lines[0].Number));
        Assert.True(Page(bench).Lines.Count < LogBook.Most);
    }

    [AvaloniaFact]
    public async Task The_page_follows_the_newest_line_only_as_long_as_the_user_stands_at_the_end()
    {
        await using var bench = await ShowAsync();
        Write(bench, 1, 200);
        Wait(bench);
        Assert.True(IsAtEnd(bench));

        // Somebody reads further up.
        var list = List(bench);
        Stage.Settle();
        bench.Window.MouseWheel(list.TranslatePoint(new Point(200, 100), bench.Window)!.Value, new Vector(0, 3));
        Stage.Settle();
        var place = Scroll(bench).Offset.Y;
        Assert.False(IsAtEnd(bench));
        Write(bench, 201, 300);
        Wait(bench);
        Assert.Equal((300, place), (list.ItemCount, Scroll(bench).Offset.Y));

        // And goes back to the end.
        Scroll(bench).ScrollToEnd();
        Stage.Settle();
        Write(bench, 301, 400);
        Wait(bench);
        Assert.True(IsAtEnd(bench));
    }

    [AvaloniaFact]
    public async Task The_newest_line_stays_in_sight_when_the_window_becomes_smaller()
    {
        await using var bench = await ShowAsync();
        Write(bench, 1, 200);
        Wait(bench);
        bench.Window.Height = 560;
        Stage.Settle();
        Stage.Settle();
        Assert.True(IsAtEnd(bench));
    }

    [AvaloniaFact]
    public async Task During_a_pause_nothing_is_lost()
    {
        await using var bench = await ShowAsync();
        Write(bench, 1, 2);
        Wait(bench);
        Page(bench).PauseCommand.Execute(null);
        Assert.Equal("Continue", Page(bench).PauseText);
        Write(bench, 3, 5);
        Wait(bench);
        Assert.Equal(["Line 1", "Line 2"], Shown(bench));

        // Another filter shows no more either, and what nobody has seen is not cleared.
        Page(bench).Search = "line";
        Assert.Equal(["Line 1", "Line 2"], Shown(bench));
        Page(bench).ClearCommand.Execute(null);
        Assert.Empty(Shown(bench));

        Page(bench).PauseCommand.Execute(null);
        Assert.Equal(["Line 3", "Line 4", "Line 5"], Shown(bench));
        Assert.Equal("Pause", Page(bench).PauseText);
    }

    [AvaloniaFact]
    public async Task The_levels_and_the_search_narrow_the_list_and_new_lines_keep_to_them()
    {
        await using var bench = await ShowAsync();
        foreach (var line in new[] { "Connected", "Tor: [warn] A route failed", "Error: Could not connect", "Tor: [notice] Bootstrapped 5%" }) bench.Book.Add(line);
        Wait(bench);
        Page(bench).Level = LogLevel.Warning;
        Assert.Equal(["A route failed", "Could not connect"], Shown(bench));
        Page(bench).Level = LogLevel.Error;
        Assert.Equal(["Could not connect"], Shown(bench));
        Page(bench).Level = LogLevel.Normal;
        Page(bench).Search = " tor ";
        Assert.Equal(["A route failed", "Bootstrapped 5%"], Shown(bench));
        Page(bench).Search = "warning: a";
        Assert.Equal(["A route failed"], Shown(bench));
        Page(bench).Search = "12:00:0";
        Assert.Equal(4, Shown(bench).Count);

        Page(bench).Search = "helper";
        Assert.Equal("No line fits.", Page(bench).WhyNone);
        bench.Book.Add("Tor: [notice] Bootstrapped 100%");
        bench.Book.Add("Bridge program: No helper was found");
        Wait(bench);
        Assert.Equal(["No helper was found"], Shown(bench));
    }

    /// <summary>3.7.7: only a part of it was in the file.</summary>
    [AvaloniaFact]
    public async Task The_export_has_all_lines_and_not_only_the_shown_ones()
    {
        await using var bench = await ShowAsync();
        Write(bench, 1, 20_000);
        Wait(bench);
        Page(bench).PauseCommand.Execute(null);
        Page(bench).Search = "Line 77";
        Write(bench, 20_001, 20_050);

        await Page(bench).ExportCommand.ExecuteAsync(null);
        var lines = bench.Files.Written!.Split('\n');
        Assert.Equal("onionhop-log-2026-10-03.txt", bench.Files.Name);
        Assert.StartsWith("OnionHop ", lines[0], StringComparison.Ordinal);
        Assert.Equal(20_050, lines.Count(line => line.Contains(" OnionHop: Line ", StringComparison.Ordinal)));
        Assert.Equal(["2026-10-03 12:00:00 OnionHop: Line 20050", ""], lines[^2..].Select(line => line.Replace("12:00:01", "12:00:00", StringComparison.Ordinal)));
    }

    [AvaloniaTheory]
    [InlineData(false, false, "Saved")]
    [InlineData(false, true, "Not saved")]
    [InlineData(true, false, "Export")]
    public async Task The_button_says_for_a_moment_what_became_of_the_file(bool hasNoPlace, bool isBroken, string text)
    {
        await using var bench = await ShowAsync();
        (bench.Files.HasNoPlace, bench.Files.IsBroken) = (hasNoPlace, isBroken);
        await Page(bench).ExportCommand.ExecuteAsync(null);
        Assert.Equal(text, Page(bench).ExportText);
        bench.Time.Advance(TimeSpan.FromSeconds(5));
        bench.Settle();
        Assert.Equal("Export", Page(bench).ExportText);

        // The error of the system has the name of the file in it.
        Assert.DoesNotContain(bench.Log, line => line.Contains("Jane", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task More_details_come_for_ten_minutes_or_until_the_button_is_pressed_again()
    {
        await using var bench = await ShowAsync();
        Assert.Equal("Detailed for 10 minutes", Page(bench).DetailText);
        var end = bench.Time.GetUtcNow() + LogDetail.Length;
        Page(bench).DetailCommand.Execute(null);
        bench.Settle();
        Assert.Equal((end, "Detailed until 12:10"), (bench.Detail.Until, Page(bench).DetailText));

        Page(bench).DetailCommand.Execute(null);
        bench.Settle();
        Assert.Equal((null, "Detailed for 10 minutes"), (bench.Detail.Until, Page(bench).DetailText));

        Page(bench).DetailCommand.Execute(null);
        bench.Time.Advance(LogDetail.Length);
        bench.Settle();
        Assert.Equal((null, "Detailed for 10 minutes"), (bench.Detail.Until, Page(bench).DetailText));
    }

    [AvaloniaFact]
    public async Task With_ArtiHop_the_button_for_more_details_says_why_it_does_nothing()
    {
        await using var bench = await ShowAsync(Stage.Settings().With(SettingsRegistry.Engine, TorEngineKind.ArtiHop));
        Assert.Equal((false, "Only Tor can say more while it runs, ArtiHop cannot."), (Page(bench).CanDetail, Page(bench).DetailTip));
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Engine, TorEngineKind.Classic));
        bench.Settle();
        Assert.Equal((true, null), (Page(bench).CanDetail, Page(bench).DetailTip));
    }

    [AvaloniaFact]
    public async Task What_the_connection_does_stands_in_the_log_in_the_right_order()
    {
        await using var bench = await ShowAsync();
        await bench.Home.DoCommand.ExecuteAsync(new HomeButton(HomeAction.Connect, ""));
        bench.Connection.Tell(new ConnectionState.NeedsPermission());
        bench.Connection.Tell(new ConnectionState.Connected(Homes.Noon, Way.Direct, null));
        await bench.Home.DoCommand.ExecuteAsync(new HomeButton(HomeAction.NewIdentity, ""));
        Wait(bench);
        Assert.Equal(["Connect: only the browser, way to Tor automatic, any exit", "Waiting for the rights of an administrator", "Connected", "New identity"], Shown(bench));
    }

    [AvaloniaFact]
    public async Task A_screen_reader_hears_a_line_as_one_and_the_words_change_with_the_language()
    {
        await using var bench = await ShowAsync();
        bench.Book.Add("Tor: [warn] A route failed");
        Wait(bench);
        Assert.Equal("2026-10-03 12:00:00 Tor: Warning: A route failed", AutomationProperties.GetName(List(bench).ContainerFromIndex(0)!));
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Language, "de"));
        bench.Settle();
        Assert.Equal(("Pause", "Exportieren", "10 Minuten ausführlich", "Fehler"), (Page(bench).PauseText, Page(bench).ExportText, Page(bench).DetailText, Page(bench).Levels[2].Text));
        Assert.Equal("Warning: ", Page(bench).Lines[0].LevelWord);
    }

    internal static async Task<AppBench> ShowAsync(AppSettings? settings = null, int width = 1000, int height = 680)
    {
        var bench = await AppBench.OpenAsync(settings);
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Window.Model.Page = PageKind.Logs;
        bench.Settle();
        return bench;
    }

    internal static LogsViewModel Page(AppBench bench) => bench.Window.Model.Logs;

    /// <summary>Lets the next heap come.</summary>
    internal static void Wait(AppBench bench)
    {
        bench.Time.Advance(LogsViewModel.Heap);
        bench.Settle();
    }

    private static void Write(AppBench bench, int first, int last)
    {
        for (var i = first; i <= last; i++) bench.Book.Add($"Line {i}");
    }

    private static List<string> Shown(AppBench bench) => [.. Page(bench).Lines.Select(line => line.Message)];

    private static LogList List(AppBench bench) => bench.Window.GetVisualDescendants().OfType<LogList>().Single();

    private static ScrollViewer Scroll(AppBench bench) => List(bench).GetVisualDescendants().OfType<ScrollViewer>().Single();

    /// <summary>The newest line stands there as a whole.</summary>
    private static bool IsAtEnd(AppBench bench)
    {
        var list = List(bench);
        return list.ContainerFromIndex(list.ItemCount - 1) is { } last && last.TranslatePoint(new Point(0, last.Bounds.Height), list)!.Value.Y <= list.Bounds.Height + 0.5;
    }
}
