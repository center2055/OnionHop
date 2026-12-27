using OnionHop.App.Controls;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Home;

/// <summary>The line of the route: what it says, and what it must not say.</summary>
public sealed class HomeRouteTests
{
    [Fact]
    public void The_relays_are_those_that_Tor_has_told()
    {
        Assert.Equal(["Only your browser", "Germany", "Netherlands", "Austria", "sees the exit"], Values(Homes.Connected(isDirect: true)));
        Assert.Equal(["Only your browser", "Snowflake", "Netherlands", "Austria", "sees the exit"], Values(Homes.Connected()));
        Assert.Equal("Bridge", Homes.Show(Homes.Connected()).Route.Stops[1].Label);
    }

    /// <summary>A country that nobody has told would be an invented one.</summary>
    [Fact]
    public void No_relay_is_shown_that_Tor_did_not_report()
    {
        IReadOnlyList<Snapshot> silent =
        [
            Snapshots.Off, Snapshots.NeedsPermission, Snapshots.Preparing, Snapshots.Connecting, Snapshots.Checking, Snapshots.Reconnecting, Snapshots.NoInternet, Snapshots.Failed, Snapshots.Disconnecting,
        ];
        Assert.All(silent, now => Assert.Equal(["Tor chooses", "Any country"], Homes.Show(now).Route.Stops.Where(stop => stop is { Place: 2 or 3, IsPlan: true }).Select(stop => stop.Value)));

        var withoutNews = Homes.Connected() with { State = new ConnectionState.Connected(Homes.Noon, Homes.Snowflake, null), Route = RouteInfo.Unknown };
        Assert.Equal(["Only your browser", "Snowflake", "Not known yet", "Not known yet", "sees the exit"], Values(withoutNews));
    }

    /// <summary>The relays are real, but nobody knows whether the apps get to them. A whole green line would promise it (#73).</summary>
    [Fact]
    public void While_it_is_not_certain_the_route_promises_nothing()
    {
        var unsure = Homes.Connected(new Coverage.WholeComputer([])) with { Tunnel = TunnelCarrying.NotSure };

        var route = Homes.Show(unsure, Homes.Settings(CoverageMode.Computer)).Route;

        Assert.True(route.Drawing.Reached < RouteDrawing.Everything);
        Assert.NotEqual(RouteTone.Protected, route.Drawing.Tone);
        Assert.Equal("", route.Stops[4].Value);
    }

    /// <summary>Not even the country of the address: with ArtiHop each page can come out somewhere else.</summary>
    [Fact]
    public void An_engine_that_hides_its_relays_has_one_stop_for_them()
    {
        var arti = Homes.Connected() with { Route = RouteInfo.Unknown with { Knowledge = RouteKnowledge.EngineDoesNotTell } };

        var home = Homes.Show(arti);

        Assert.Equal(["Only your browser", "Relays not shown", "sees another address"], home.Route.Stops.Select(stop => stop.Value));
        Assert.Equal((true, 3, false), (home.Route.Drawing.HidesRelays, home.Route.Stops[1].Width, home.Exit.IsLive));
        Assert.Equal(1, Homes.Show(Homes.Failed(ReasonCode.CountryHasNoExit) with { Route = arti.Route }).Route.Drawing.BrokenAt);
    }

    [Fact]
    public void Before_there_is_a_connection_the_stops_show_what_is_chosen()
    {
        var settings = Homes.Settings()
            .With(SettingsRegistry.Bridges, BridgeUse.WebTunnel).With(SettingsRegistry.ExitCountry, "SE").With(SettingsRegistry.EntryCountry, "NO");

        Assert.Equal(["Only your browser", "WebTunnel", "Tor chooses", "Sweden", "sees your address"], Values(Snapshots.Off, settings));
        Assert.Equal("Norway", Values(Snapshots.Off, settings.With(SettingsRegistry.Bridges, BridgeUse.Never))[1]);
        Assert.Equal("Your bridges", Values(Snapshots.Off, settings.With(SettingsRegistry.Bridges, BridgeUse.Own))[1]);
        Assert.Equal("Relay ABCDEF01", Values(Snapshots.Off, settings.With(SettingsRegistry.ExitRelay, "ABCDEF0123456789ABCDEF0123456789ABCDEF01"))[3]);
        Assert.All(Homes.Show(Snapshots.Off, settings).Route.Stops.Take(4), stop => Assert.True(stop.IsPlan));
    }

    /// <summary>3.13: people took it for certain and wrote that the exit was wrong.</summary>
    [Fact]
    public void The_country_of_a_relay_is_called_an_estimate()
    {
        var stops = Homes.Show(Homes.Connected(isDirect: true)).Route.Stops;

        Assert.Equal("bear. The country is an estimate and can be wrong.", stops[1].Tip);
        Assert.Equal("kestrel. The country is an estimate and can be wrong.", stops[3].Tip);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0.25)]
    [InlineData(15, 1)]
    [InlineData(45, 1.5)]
    [InlineData(75, 2)]
    [InlineData(100, 3)]
    public void The_line_grows_with_the_percent(int percent, double reached) =>
        Assert.Equal(reached, Homes.Show(Homes.In(new ConnectionState.Connecting(Homes.Try(Way.Direct, AttemptResult.Running, percent), 3))).Route.Drawing.Reached);

    [Fact]
    public void What_should_go_through_Tor_stops_at_a_bar_while_Tor_is_away()
    {
        var away = Snapshots.Reconnecting with { Coverage = new Coverage.WholeComputer([]), TrafficBlocked = true };

        var home = Homes.Show(away, Homes.Settings(CoverageMode.Computer));

        Assert.Equal((true, false, RouteTone.Trouble), (home.Route.Drawing.IsShut, home.Route.Drawing.HasDirectLine, home.Route.Drawing.Tone));
        Assert.Equal(("Nothing leaves without Tor.", "Blocked"), (home.Route.Note, home.Route.Stops[4].Value));
        Assert.Equal(["Restore internet"], home.Buttons.Select(button => button.Text));
    }

    [Fact]
    public void Where_nothing_gets_out_there_is_no_line_past_Tor_either()
    {
        Assert.All([Snapshots.NoInternet, Homes.Failed(ReasonCode.NoNetwork)], now =>
        {
            var route = Homes.Show(now).Route;
            Assert.Equal((false, "", "No connection"), (route.Drawing.HasDirectLine, route.Note, route.Stops[4].Value));
        });
    }

    [Theory]
    [InlineData(ReasonCode.NoTraffic, 4)]
    [InlineData(ReasonCode.CountryHasNoExit, 3)]
    [InlineData(ReasonCode.NoBridges, 1)]
    [InlineData(ReasonCode.PortBusy, 0)]
    public void A_failure_stands_where_it_happened(ReasonCode code, int place)
    {
        var route = Homes.Show(Homes.Failed(code)).Route;

        Assert.Equal(place, route.Drawing.BrokenAt);
        Assert.Equal((true, "Stopped here"), (route.Stops[place].IsWarm, route.Stops[place].Value));
    }

    private static List<string> Values(Snapshot now, AppSettings? settings = null) => [.. Homes.Show(now, settings).Route.Stops.Select(stop => stop.Value)];
}
