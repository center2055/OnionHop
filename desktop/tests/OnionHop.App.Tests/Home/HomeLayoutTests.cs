using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>Every state and every reason with the longest words there are, in every size of the window that has its own layout.</summary>
public sealed class HomeLayoutTests
{
    private static readonly IReadOnlyList<string> StayingParts = ["StartButton", "Address", "Relays", "Words", "ModeField", "ExitField", "WayField", "Protection"];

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
            problems.AddRange(Visible<TextBlock>(bench).Where(text => text.Name is "Headline" or "Sentence" or "Note" or "Label" or "Value" && IsCut(text)).Select(text => $"{name}: '{text.Text}' is cut off"));
            var rows = Buttons(bench).Select(button => Place(bench, button).Y).Distinct().Count();
            if (rows > 1) problems.Add($"{name}: the buttons need {rows} rows");
            problems.AddRange(Fixed(bench).Except(places).Select(part => $"{name}: {part.Name} moves to {part.Place}"));

            // Only a rare long name gets smaller letters, and never the words of a state.
            if (Find<RelayBoxes>(bench, "Relays") is { ValueSize: var letters and not 15 }) problems.Add($"{name}: the letters in the boxes have the size {letters}");
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    /// <summary>What stands beside the buttons is of any length, and a state can have two of them, one or none.</summary>
    [AvaloniaTheory]
    [InlineData("de", 1000, 680, 100)]
    [InlineData("fa", 1000, 680, 100)]
    [InlineData("de", 760, 560, 100)]
    [InlineData("fa", 760, 560, 100)]
    [InlineData("de", 1000, 680, 125)]
    [InlineData("de", 1000, 680, 150)]
    [InlineData("fa", 1000, 680, 150)]
    [InlineData("de", 760, 560, 150)]
    [InlineData("fa", 760, 560, 150)]
    public async Task The_longest_sentence_has_room_beside_all_buttons_and_moves_none(string language, double width, double height, int textSize)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language, textSize: textSize));
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        bench.Settle();
        var texts = Texts.Of(Language.All.First(known => known.Code == language));
        var longest = new[] { ("others", "sitesUnused"), ("othersAndSites", "oldApps"), ("someAndSites", "oldApps") }.Select(both => $"{texts[$"note.{both.Item1}"]} {texts[$"note.{both.Item2}"]}").MaxBy(text => text.Length)!;
        Assert.All(texts.Keys.Where(key => key.StartsWith("note.", StringComparison.Ordinal)), key => Assert.True(texts[key].Length <= longest.Length));
        var (note, help, strip) = (Find<TextBlock>(bench, "Note"), Find<ItemsControl>(bench, "Help"), Place(bench, Visible<StripView>(bench).Single()));
        var (places, first) = (Fixed(bench), StartOf(bench, Buttons(bench).First()));
        IReadOnlyList<ImmutableArray<HomeButton>> all =
            [[], .. States().Select(state => HomeText.From(state.Now, bench.Data.Settings.Current, texts, Homes.Facts).Buttons).DistinctBy(buttons => string.Join('|', buttons.Select(button => button.Text)))];
        Assert.Contains(all, buttons => buttons.Length == 1);
        Assert.Contains(all, buttons => buttons.Length == 2);

        foreach (var buttons in all)
        {
            help.ItemsSource = buttons;
            note.Text = longest;
            bench.Settle();

            var name = string.Join(", ", buttons.Select(button => button.Text));
            var place = Place(bench, note);
            Assert.False(IsCut(note), $"'{longest}' is cut off beside {name}.");
            Assert.True(place.Bottom <= strip.Top, $"'{longest}' leaves the card beside {name}.");
            Assert.All(Buttons(bench), button => Assert.False(Place(bench, button).Intersects(place), $"'{longest}' lies over {name}."));
            Assert.Equal(places, Fixed(bench, first));
            if (buttons.Length > 0) Assert.Equal(first, StartOf(bench, Buttons(bench).First()));
        }
    }

    /// <summary>The names of countries are long, and at first German ones were cut in two.</summary>
    [AvaloniaTheory]
    [InlineData("en", 1000, 680, 100)]
    [InlineData("de", 1000, 680, 100)]
    [InlineData("de", 760, 560, 100)]
    [InlineData("de", 1000, 680, 150)]
    [InlineData("de", 760, 560, 150)]
    [InlineData("ru", 760, 560, 100)]
    [InlineData("ru", 1000, 680, 150)]
    [InlineData("fa", 760, 560, 100)]
    [InlineData("fa", 1000, 680, 150)]
    [InlineData("ckb", 1000, 680, 150)]
    public async Task Every_country_with_an_exit_can_be_read_in_two_lines(string language, double width, double height, int textSize)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language, textSize: textSize));
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Show();
        var problems = new List<string>();

        foreach (var country in BundledData.ExitCountries.Where(country => country.Exits > 0).Select(country => country.Code))
        {
            var relay = new RelayHop("tulip", country);
            bench.Tell(Homes.Connected(isDirect: true) with { Route = new RouteInfo(RouteKnowledge.Known, relay, FirstIsBridge: false, relay, relay) });

            var values = Visible<TextBlock>(bench).Where(text => text is { Name: "Value", DataContext: RelayBox }).ToList();
            Assert.Equal(3, values.Count);
            problems.AddRange(values.Where(text => IsCut(text) || text.TextLayout.TextLines.Count > 2).Select(text => $"{text.Text} is cut off"));
            if (values[0].FontSize * textSize / 100 < 12) problems.Add($"{values[0].Text} is too small to read: {values[0].FontSize}");
        }

        Assert.Empty(problems.Distinct());
    }

    /// <summary>There is one line of it, and on a real desktop the first words for it were cut off.</summary>
    [AvaloniaTheory]
    [InlineData("en", 1000)]
    [InlineData("de", 1000)]
    [InlineData("en", 760)]
    [InlineData("de", 760)]
    public async Task What_a_chosen_country_does_can_be_read_before_the_connect(string language, double width)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language).With(SettingsRegistry.ExitCountry, "AT"));
        (bench.Window.MinWidth, bench.Window.Width) = (0, width);
        bench.Window.Show();
        bench.Settle();

        var hint = Assert.Single(Visible<TextBlock>(bench), text => text.Text == Texts.Of(Language.All.First(known => known.Code == language))["exit.later"]);

        Assert.False(IsCut(hint), $"'{hint.Text}' is cut off.");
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
        bench.Outside.Answer = _ => address;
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
        bench.Outside.Answer = _ => "192.0.2.144";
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
        yield return ("not certain and more", Homes.Connected(whole) with { Tunnel = TunnelCarrying.NotSure, Notices = ConnectionNotices.WereOutside });
        yield return ("two notices", Homes.Connected(whole) with { Notices = ConnectionNotices.WereOutside | ConnectionNotices.ForeignProxy });
        yield return ("two others", Homes.Connected(some) with { Notices = ConnectionNotices.OldConnections | ConnectionNotices.ForeignProxy | ConnectionNotices.OtherExit });
        yield return ("the last two", Homes.Connected(whole) with { Notices = ConnectionNotices.OtherExit | ConnectionNotices.NoIpv6InTunnel });
        yield return ("reconnecting", Snapshots.Reconnecting with { Coverage = whole, TrafficBlocked = true });
        yield return ("reconnecting in the tunnel", Homes.Connected(whole) with { State = Snapshots.Reconnecting.State });
        yield return ("reconnecting, not certain", Homes.Connected(some) with { State = Snapshots.Reconnecting.State, Tunnel = TunnelCarrying.NotSure });
        yield return ("no internet", Snapshots.NoInternet with { Coverage = whole, TrafficBlocked = true });
        yield return ("disconnecting", Snapshots.Disconnecting);
        yield return ("blocked", Snapshot.Off with { TrafficBlocked = true });
        yield return ("blocked, once with a hole", Snapshot.Off with { TrafficBlocked = true, Notices = ConnectionNotices.BlockWasDamaged });
        yield return ("some apps blocked", Snapshot.Off with { TrafficBlocked = true, BlocksOnlyApps = true });
        yield return ("Tor-only", Snapshots.Off with { TorOnly = TorOnlyState.On });
        yield return ("Tor-only, and it does not hold", Snapshots.Off with { TorOnly = TorOnlyState.Damaged });
        yield return ("two about the walls", Homes.Connected(whole) with { TrafficBlocked = true, TorOnly = TorOnlyState.Damaged, Notices = ConnectionNotices.BlockWasDamaged });
        yield return ("left over", Snapshot.Off with { CleanUpNeeded = true });
        yield return ("a tunnel left over", Snapshot.Off with { CleanUpNeeded = true, RepairNeeded = true });
        yield return ("rules of 3.x left over", Snapshot.Off with { CleanUpNeeded = true, RepairNeeded = true, HasOldVersionLeft = true });
        foreach (var code in Enum.GetValues<ReasonCode>().Where(code => code != ReasonCode.Canceled))
        {
            var failed = Homes.Failed(code, Homes.Try(Homes.Snowflake, AttemptResult.Failed, 5, code));
            yield return ($"{code}", failed);
            yield return ($"{code} and blocked", failed with { TrafficBlocked = true });
            yield return ($"{code} and some apps blocked", failed with { TrafficBlocked = true, BlocksOnlyApps = true, Coverage = some });
        }
    }

    /// <summary>What stands in the upper card, with the letters and not with the room that they could take.</summary>
    private static List<(string Name, Rect Place)> Parts(AppBench bench) =>
    [
        ("start button", Place(bench, Find<StartButton>(bench, "StartButton"))),
        ("address", Place(bench, Find<Border>(bench, "Address"))),
        .. Buttons(bench).Select(button => ($"button {((HomeButton)button.DataContext!).Text}", Place(bench, button))),
        .. Visible<TextBlock>(bench).Where(text => text.Name is "Headline" or "Sentence" || (text.Name == "Note" && text.Text!.Length > 0)).Select(text => (text.Name!, Place(bench, text))),
        ("row below", Place(bench, Visible<StripView>(bench).Single())),
        .. Visible<TextBlock>(bench).Where(text => text.DataContext is RelayBox).Select(text => ($"relay {text.Name} {((RelayBox)text.DataContext!).Place}", Place(bench, text))),
    ];

    /// <summary>What stands at the same place in every state. Its size counts too, or what is below it would jump.</summary>
    private static List<(string Name, Rect Place)> Fixed(AppBench bench) => Fixed(bench, StartOf(bench, Buttons(bench).First()));

    private static List<(string Name, Rect Place)> Fixed(AppBench bench, Rect firstButton) =>
    [
        .. StayingParts.Select(name => (name, Place(bench, Find<Control>(bench, name)))),
        ("first button", firstButton),
        ("row below", Place(bench, Visible<StripView>(bench).Single())),
    ];

    /// <summary>Its words, and with them its width, are other ones in each state.</summary>
    private static Rect StartOf(AppBench bench, Control control)
    {
        var place = Place(bench, control);
        return bench.Window.FlowDirection == FlowDirection.RightToLeft ? new Rect(place.Right, place.Y, 0, place.Height) : place.WithWidth(0);
    }

    /// <summary>It ends with dots, or a word is cut in two or leaves its room.</summary>
    private static bool IsCut(TextBlock text)
    {
        var lines = text.TextLayout.TextLines;
        return text.TextLayout.Width > text.Bounds.Width + 0.5
            || lines.Any(line => line.HasCollapsed)
            || lines.SkipLast(1).Any(line => text.Text![line.FirstTextSourceIndex + line.Length - 1] is not (' ' or '-'));
    }

    private static IEnumerable<Button> Buttons(AppBench bench) => Visible<Button>(bench).Where(button => button.DataContext is HomeButton);

    private static T Find<T>(AppBench bench, string name) where T : Control => Visible<T>(bench).Single(control => control.Name == name);

    private static IEnumerable<T> Visible<T>(AppBench bench) where T : Control => bench.Window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static Rect Place(AppBench bench, Control control)
    {
        // Letters stand in the middle or at one side of the room that a text has.
        var own = control is TextBlock text && text.TextLayout.Width < text.Bounds.Width && text.TextAlignment == TextAlignment.Center
            ? new Rect(new Point((text.Bounds.Width - text.TextLayout.Width) / 2, 0), new Size(text.TextLayout.Width, text.Bounds.Height))
            : new Rect(control.Bounds.Size);
        var (from, to) = (control.TranslatePoint(own.TopLeft, bench.Window)!.Value, control.TranslatePoint(own.BottomRight, bench.Window)!.Value);
        return new Rect(new Point(Math.Min(from.X, to.X), from.Y), new Point(Math.Max(from.X, to.X), to.Y));
    }
}
