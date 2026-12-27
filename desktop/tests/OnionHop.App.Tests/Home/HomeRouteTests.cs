using OnionHop.App.Tests.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Home;

/// <summary>The boxes of the relays and the sentence below them: what they say, and what they must not say.</summary>
public sealed class HomeRouteTests
{
    private static readonly Coverage All = new Coverage.WholeComputer([]);

    [Fact]
    public void The_relays_are_those_that_Tor_has_told()
    {
        Assert.Equal(["Germany", "Netherlands", "Austria"], Values(Homes.Connected(isDirect: true)));
        Assert.Equal(["Snowflake", "Netherlands", "Austria"], Values(Homes.Connected()));
        Assert.Equal(["Bridge", "Middle", "Exit"], Homes.Show(Homes.Connected()).Route.Boxes.Select(box => box.Label));
        Assert.Equal("First relay", Homes.Show(Homes.Connected(isDirect: true)).Route.Boxes[0].Label);
    }

    /// <summary>A country that nobody has told would be an invented one.</summary>
    [Fact]
    public void No_relay_is_shown_that_Tor_did_not_report()
    {
        IReadOnlyList<Snapshot> silent =
        [
            Snapshots.Off, Snapshots.NeedsPermission, Snapshots.Preparing, Snapshots.Connecting, Snapshots.Checking, Snapshots.Reconnecting, Snapshots.NoInternet, Snapshots.Failed, Snapshots.Disconnecting,
        ];
        Assert.All(silent, now => Assert.Equal(["Tor chooses", "Any country"], Homes.Show(now).Route.Boxes.Where(box => box is { Place: 2 or 3, IsPlan: true }).Select(box => box.Value)));

        var withoutNews = Homes.Connected() with { State = new ConnectionState.Connected(Homes.Noon, Homes.Snowflake, null), Route = RouteInfo.Unknown };
        Assert.Equal(["Snowflake", "Not known yet", "Not known yet"], Values(withoutNews));
        Assert.Equal([false, true, true], Homes.Show(withoutNews).Route.Boxes.Select(box => box.IsPlan));
    }

    /// <summary>Tor tells its relays a little later than the page that shows the address, and that page knows the country of the exit as well.</summary>
    [Fact]
    public void The_country_of_the_exit_can_also_come_from_the_page_that_showed_the_address()
    {
        var home = Homes.Show(Homes.Connected() with { Route = RouteInfo.Unknown });

        Assert.Equal(["Snowflake", "Not known yet", "Austria"], home.Route.Boxes.Select(box => box.Value));
        Assert.Equal((false, "The country is an estimate and can be wrong."), (home.Route.Boxes[2].IsPlan, home.Route.Boxes[2].Tip));
    }

    /// <summary>Nobody can choose it, so it says instead what it is good for.</summary>
    [Fact]
    public void The_middle_relay_explains_itself_whether_it_is_known_or_not() =>
        Assert.All([Snapshots.Off, Homes.Connected()], now => Assert.StartsWith("It sees neither you nor the websites.", Homes.Show(now).Route.Boxes[1].Tip, StringComparison.Ordinal));

    /// <summary>The relays are real, but nobody knows whether the apps get to them. Green arrows would promise it (#73).</summary>
    [Fact]
    public void While_it_is_not_certain_the_route_promises_nothing()
    {
        var unsure = Homes.Connected(All) with { Tunnel = TunnelCarrying.NotSure };

        var home = Homes.Show(unsure, Homes.Settings(CoverageMode.Computer));

        Assert.False(home.Route.IsCertain);
        Assert.Equal(["Snowflake", "Netherlands", "Austria"], home.Route.Boxes.Select(box => box.Value));
        Assert.DoesNotContain(home.Route.Boxes, box => box.IsNext || box.IsWarm);
        Assert.True(Homes.Show(unsure with { Tunnel = TunnelCarrying.Yes }, Homes.Settings(CoverageMode.Computer)).Route.IsCertain);
    }

    /// <summary>Not even the country of the address: with ArtiHop each page can come out somewhere else.</summary>
    [Fact]
    public void An_engine_that_hides_its_relays_has_one_box_for_them()
    {
        var arti = Homes.Connected() with { Route = RouteInfo.Unknown with { Knowledge = RouteKnowledge.EngineDoesNotTell } };

        var home = Homes.Show(arti);

        Assert.Equal("Tor: Relays not shown", Assert.Single(home.Route.Boxes).Name);
        Assert.Equal((true, false), (home.Route.IsCertain, home.Exit.IsLive));
        Assert.All([1, 48, 90], percent => Assert.True(Assert.Single(Homes.Show(At(percent) with { Route = arti.Route }).Route.Boxes).IsNext));
        Assert.True(Assert.Single(Homes.Show(Homes.Failed(ReasonCode.CountryHasNoExit) with { Route = arti.Route }).Route.Boxes).IsWarm);
    }

    [Fact]
    public void Before_there_is_a_connection_the_boxes_show_what_is_chosen()
    {
        var settings = Homes.Settings()
            .With(SettingsRegistry.Bridges, BridgeUse.WebTunnel).With(SettingsRegistry.ExitCountry, "SE").With(SettingsRegistry.EntryCountry, "NO");

        Assert.Equal(["WebTunnel", "Tor chooses", "Sweden"], Values(Snapshots.Off, settings));
        Assert.Equal("Norway", Values(Snapshots.Off, settings.With(SettingsRegistry.Bridges, BridgeUse.Never))[0]);
        Assert.Equal("Your bridges", Values(Snapshots.Off, settings.With(SettingsRegistry.Bridges, BridgeUse.Own))[0]);
        Assert.Equal("Relay ABCDEF01", Values(Snapshots.Off, settings.With(SettingsRegistry.ExitRelay, "ABCDEF0123456789ABCDEF0123456789ABCDEF01"))[2]);
        Assert.All(Homes.Show(Snapshots.Off, settings).Route.Boxes, box => Assert.True(box.IsPlan));
    }

    /// <summary>3.13: people took it for certain and wrote that the exit was wrong.</summary>
    [Fact]
    public void The_country_of_a_relay_is_called_an_estimate()
    {
        var boxes = Homes.Show(Homes.Connected(isDirect: true)).Route.Boxes;

        Assert.Equal("bear. The country is an estimate and can be wrong.", boxes[0].Tip);
        Assert.Equal("kestrel. The country is an estimate and can be wrong.", boxes[2].Tip);
    }

    /// <summary>A tip that says the same again helps nobody, and a screen reader reads it out too.</summary>
    [Fact]
    public void No_tip_repeats_what_stands_in_the_box()
    {
        foreach (var now in new[] { Snapshots.Off, Snapshots.Connecting, Homes.Connected(), Homes.Connected() with { Route = RouteInfo.Unknown }, Homes.Failed(ReasonCode.CountryHasNoExit) })
        {
            Assert.DoesNotContain(Homes.Show(now).Route.Boxes, box => box.Tip == box.Value);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(14, 1)]
    [InlineData(15, 2)]
    [InlineData(74, 2)]
    [InlineData(75, 3)]
    [InlineData(100, 3)]
    public void The_box_of_the_relay_that_Tor_is_on_its_way_to_is_marked(int percent, int place)
    {
        var away = Homes.In(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), Homes.Try(Way.Direct, AttemptResult.Running, percent), null));

        Assert.All([At(percent), away], now => Assert.Equal(place, Homes.Show(now).Route.Boxes.SingleOrDefault(box => box.IsNext)?.Place ?? 0));
    }

    [Fact]
    public void While_no_relay_is_being_made_none_is_marked()
    {
        Assert.All(
            [Snapshots.Off, Snapshots.NeedsPermission, Snapshots.Preparing, Snapshots.Reconnecting, Snapshots.NoInternet, Snapshots.Failed, Snapshots.Disconnecting, Homes.Connected()],
            now => Assert.DoesNotContain(Homes.Show(now).Route.Boxes, box => box.IsNext));
        Assert.Equal(3, Assert.Single(Homes.Show(Snapshots.Checking).Route.Boxes, box => box.IsNext).Place);
    }

    /// <summary>Until Tor has said something, not even the first one is more than a wish.</summary>
    [Fact]
    public void The_first_box_is_no_plan_any_more_as_soon_as_Tor_is_on_its_way()
    {
        Assert.Equal([true, true, true], Plans(At(0)));
        Assert.All([At(1), At(90), Snapshots.Checking], now => Assert.Equal([false, true, true], Plans(now)));

        static IEnumerable<bool> Plans(Snapshot now) => Homes.Show(now).Route.Boxes.Select(box => box.IsPlan);
    }

    [Fact]
    public void After_a_failure_the_first_box_is_called_what_was_tried()
    {
        Assert.Equal("Bridge", LabelAfter(Homes.Snowflake));
        Assert.Equal("First relay", LabelAfter(Way.Direct));

        static string LabelAfter(Way way) =>
            Homes.Show(Homes.Failed(ReasonCode.NothingAnswered, Homes.Try(way, AttemptResult.Failed, 5, ReasonCode.NothingAnswered))).Route.Boxes[0].Label;
    }

    /// <summary>While it is off the headline says it, and the same thing twice is only more to read.</summary>
    [Fact]
    public void The_sentence_below_the_relays_only_speaks_when_something_runs_or_is_blocked()
    {
        Assert.Equal("", Homes.Show(Snapshots.Off).Note);
        Assert.Equal("", Homes.Show(Snapshot.Off with { CleanUpNeeded = true, SystemProxyOn = true }).Note);
        Assert.All([false, true], isLeftOver => Assert.Equal("Nothing leaves without Tor.", Homes.Show(Snapshot.Off with { TrafficBlocked = true, CleanUpNeeded = isLeftOver }).Note));
        Assert.Equal("Until then, everything connects without Tor.", Homes.Show(Snapshots.Connecting).Note);
        Assert.Equal("Other apps connect without Tor.", Homes.Show(Homes.Connected()).Note);
        Assert.Equal("Everything connects without Tor.", Homes.Show(Snapshots.Failed).Note);
    }

    [Fact]
    public void While_Tor_is_away_and_everything_is_blocked_the_page_says_it_and_offers_the_way_out()
    {
        var away = Snapshots.Reconnecting with { Coverage = All, TrafficBlocked = true };

        var home = Homes.Show(away, Homes.Settings(CoverageMode.Computer));

        Assert.Equal((false, "Nothing leaves without Tor."), (home.Route.IsCertain, home.Note));
        Assert.Equal(["Restore internet"], home.Buttons.Select(button => button.Text));
    }

    [Fact]
    public void Where_nothing_gets_out_nothing_is_said_to_go_past_Tor() =>
        Assert.All([Snapshots.NoInternet, Homes.Failed(ReasonCode.NoNetwork)], now => Assert.Equal("", Homes.Show(now).Note));

    [Theory]
    [InlineData(ReasonCode.CountryHasNoExit, 3)]
    [InlineData(ReasonCode.NoBridges, 1)]
    public void A_failure_stands_in_the_box_where_it_happened(ReasonCode code, int place)
    {
        var box = Assert.Single(Homes.Show(Homes.Failed(code)).Route.Boxes, box => box.IsWarm);

        Assert.Equal((place, "Stopped here", false), (box.Place, box.Value, box.IsPlan));
    }

    /// <summary>A mark at a relay would blame a wrong one. The headline and the sentence say what it was.</summary>
    [Theory]
    [InlineData(ReasonCode.NoTraffic, "Websites do not load", "Tor was ready, but no data came.")]
    [InlineData(ReasonCode.PortBusy, "Port 9050 is in use", "Another program uses it, maybe a second Tor.")]
    public void A_failure_on_this_computer_or_behind_the_exit_marks_no_relay(ReasonCode code, string headline, string sentence)
    {
        var arti = Homes.Settings().With(SettingsRegistry.Engine, TorEngineKind.ArtiHop);

        var home = Homes.Show(Homes.Failed(code));

        Assert.Equal((headline, sentence), (home.Headline, home.Sentence));
        Assert.All([home, Homes.Show(Homes.Failed(code), arti)], shown => Assert.DoesNotContain(shown.Route.Boxes, box => box.IsWarm || box.Value == "Stopped here"));
    }

    private static Snapshot At(int percent) => Homes.In(new ConnectionState.Connecting(Homes.Try(Way.Direct, AttemptResult.Running, percent), 3));

    private static List<string> Values(Snapshot now, AppSettings? settings = null) => [.. Homes.Show(now, settings).Route.Boxes.Select(box => box.Value)];
}
