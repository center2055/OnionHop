using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>Every state and every reason with the longest words there are, in every size of the window that has its own layout.</summary>
public sealed class HomeLayoutTests
{
    private static readonly IReadOnlyList<string> StayingParts = ["StartButton", "Address", "Route", "Words", "ModeField", "ExitField", "WayField", "Protection"];

    /// <summary>
    /// 3.8.5: with some states the address became small and the buttons were pushed out. And what stands in a state must
    /// never move the button to connect or a choice, or somebody presses what was not there before.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("en", 1000, 680, 100)]
    [InlineData("de", 1000, 680, 100)]
    [InlineData("fa", 1000, 680, 100)]
    [InlineData("de", 760, 560, 100)]
    [InlineData("fa", 760, 560, 100)]
    [InlineData("de", 1500, 960, 100)]
    [InlineData("de", 1000, 680, 150)]
    [InlineData("fa", 1000, 680, 150)]
    [InlineData("de", 760, 560, 150)]
    [InlineData("fa", 760, 560, 150)]
    public async Task Nothing_lies_over_something_else_and_the_buttons_stay_in_a_row(string language, double width, double height, int textSize)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language, textSize: textSize).With(SettingsRegistry.Coverage, CoverageMode.Computer));
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Settle();
        var isPico = bench.Window.Classes.Contains("pico");
        var places = Fixed(bench);
        var card = Place(bench, Visible<Border>(bench).First(border => border.Classes.Contains("card")));
        var problems = new List<string>();

        foreach (var (name, now) in States())
        {
            bench.Tell(now);
            var parts = Parts(bench);
            problems.AddRange(
                from one in parts
                from other in parts
                where string.CompareOrdinal(one.Name, other.Name) < 0 && one.Place.Deflate(1).Intersects(other.Place.Deflate(1))
                select $"{name}: {one.Name} lies over {other.Name}");
            problems.AddRange(parts.Where(part => !card.Contains(part.Place)).Select(part => $"{name}: {part.Name} does not fit"));
            problems.AddRange(
                from text in Visible<TextBlock>(bench)
                where text.Name is "Headline" or "Sentence" && text.TextLayout.TextLines.Any(line => line.HasCollapsed)
                select $"{name}: {text.Name} is cut off");
            var rows = Buttons(bench).Select(button => Place(bench, button).Y).Distinct().Count();
            if (!isPico && rows > 1) problems.Add($"{name}: the buttons need {rows} rows");
            problems.AddRange(Fixed(bench).Except(places).Select(part => $"{name}: {part.Name} moves to {part.Place}"));
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [AvaloniaTheory]
    [InlineData("192.0.2.144", 1000)]
    [InlineData("192.0.2.144", 760)]
    [InlineData("2001:db8:1111:2222:3333:4444:5555:6666", 1000)]
    [InlineData("2001:db8:1111:2222:3333:4444:5555:6666", 760)]
    public async Task The_address_is_the_largest_in_its_card_and_a_long_one_still_fits(string address, double width)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings("de"));
        (bench.Window.MinWidth, bench.Window.Width) = (0, width);
        bench.Outside.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(address) };
        bench.Window.Show();
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        bench.Settle();

        var card = Find<Border>(bench, "Address");
        var texts = card.GetVisualDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible && text.Text?.Length > 0).ToList();
        var shown = texts.Single(text => text.Text == address);

        Assert.True(Place(bench, card).Contains(Place(bench, shown)), $"{Place(bench, shown)} is not in {Place(bench, card)}.");
        // One of version 6 is as wide as the card and no wider, so there its letters cannot be the largest.
        if (address.Contains('.')) Assert.All(texts.Where(text => text != shown), other => Assert.True(Place(bench, other).Height < Place(bench, shown).Height));
    }

    /// <summary>The headline stands in a box of its own that makes long ones smaller, and in a small window that box cut its Persian letters off below.</summary>
    [AvaloniaTheory]
    [InlineData(1000, 680)]
    [InlineData(760, 560)]
    public async Task No_text_loses_what_stands_below_its_line(double width, double height)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings("fa"));
        bench.Outside.Answer = _ => HomeViewModelTests.Says("192.0.2.144");
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Settle();
        await bench.Home.ToggleAddressCommand.ExecuteAsync(null);
        bench.Settle();

        // What scrolls may cut off, because the rest can be scrolled to.
        var cut =
            from text in Visible<TextBlock>(bench)
            let below = new Point(0, text.Bounds.Height + (text.LineHeight / 4))
            from box in text.GetSelfAndVisualAncestors().TakeWhile(box => box is not ScrollContentPresenter).OfType<Control>()
            where box.ClipToBounds && text.TranslatePoint(below, box)!.Value.Y > box.Bounds.Height
            select $"{text.Text} is cut off by {box.GetType().Name}";
        Assert.Empty(cut.Distinct());
    }

    private static IEnumerable<(string Name, Snapshot Now)> States()
    {
        var whole = new Coverage.WholeComputer([]);
        var some = new Coverage.SomeApps([.. Enumerable.Range(1, 12).Select(i => Homes.App($"{i}.exe", TrafficPath.Tor))]);
        yield return ("off", Snapshots.Off);
        yield return ("permission", Snapshots.NeedsPermission);
        yield return ("preparing", Snapshots.Preparing);
        yield return ("connecting", Snapshots.Connecting);
        yield return ("checking", Snapshots.Checking);
        yield return ("connected", Homes.Connected(whole));
        yield return ("some apps", Homes.Connected(some));
        yield return ("not certain", Homes.Connected(whole) with { Tunnel = TunnelCarrying.NotSure });
        yield return ("reconnecting", Snapshots.Reconnecting with { Coverage = whole, TrafficBlocked = true });
        yield return ("no internet", Snapshots.NoInternet with { Coverage = whole, TrafficBlocked = true });
        yield return ("disconnecting", Snapshots.Disconnecting);
        yield return ("blocked", Snapshot.Off with { TrafficBlocked = true });
        yield return ("left over", Snapshot.Off with { CleanUpNeeded = true });
        foreach (var code in Enum.GetValues<ReasonCode>().Where(code => code != ReasonCode.Canceled))
        {
            var failed = Homes.Failed(code, Homes.Try(Homes.Snowflake, AttemptResult.Failed, 5, code));
            yield return ($"{code}", failed);
            yield return ($"{code} and blocked", failed with { TrafficBlocked = true });
        }
    }

    /// <summary>What stands in the upper card, with the letters and not with the room that they could take.</summary>
    private static List<(string Name, Rect Place)> Parts(AppBench bench) =>
    [
        ("start button", Place(bench, Find<StartButton>(bench, "StartButton"))),
        ("address", Place(bench, Find<Border>(bench, "Address"))),
        .. Buttons(bench).Select(button => ($"button {((HomeButton)button.DataContext!).Text}", Place(bench, button))),
        .. Visible<TextBlock>(bench).Where(text => text.Name is "Headline" or "Sentence").Select(text => (text.Name!, Place(bench, text))),
        ("row below", Place(bench, Visible<StripView>(bench).Single())),
        .. Visible<TextBlock>(bench).Where(text => text.Name is "Label" or "Value" && text.FindAncestorOfType<RouteLine>() is not null).Select(text => ($"stop {text.Name} {((OnionHop.App.Controls.RouteStop)text.DataContext!).Place}", Place(bench, text))),
    ];

    /// <summary>What stands at the same place in every state. Its size counts too, or what is below it would jump.</summary>
    private static List<(string Name, Rect Place)> Fixed(AppBench bench) =>
    [
        .. StayingParts.Select(name => (name, Place(bench, Find<Control>(bench, name)))),
        ("row below", Place(bench, Visible<StripView>(bench).Single())),
    ];

    private static IEnumerable<Button> Buttons(AppBench bench) => Visible<Button>(bench).Where(button => button.DataContext is HomeButton);

    private static T Find<T>(AppBench bench, string name) where T : Control => Visible<T>(bench).Single(control => control.Name == name);

    private static IEnumerable<T> Visible<T>(AppBench bench) where T : Control => bench.Window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static Rect Place(AppBench bench, Control control)
    {
        // Letters stand in the middle or at one side of the room that a text has.
        var own = control is TextBlock text && text.TextLayout.Width < text.Bounds.Width && text.TextAlignment == Avalonia.Media.TextAlignment.Center
            ? new Rect(new Point((text.Bounds.Width - text.TextLayout.Width) / 2, 0), new Size(text.TextLayout.Width, text.Bounds.Height))
            : new Rect(control.Bounds.Size);
        var (from, to) = (control.TranslatePoint(own.TopLeft, bench.Window)!.Value, control.TranslatePoint(own.BottomRight, bench.Window)!.Value);
        return new Rect(new Point(Math.Min(from.X, to.X), from.Y), new Point(Math.Max(from.X, to.X), to.Y));
    }
}
