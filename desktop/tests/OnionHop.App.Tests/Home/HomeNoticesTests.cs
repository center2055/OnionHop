using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>What the connection has to say besides its state, and what Home makes of it.</summary>
public sealed class HomeNoticesTests
{
    private const string Hole = "A part of the block is missing, so something may get past Tor.";

    private static readonly Coverage All = new Coverage.WholeComputer([]);

    [Theory]
    [InlineData(ConnectionNotices.None, "The system proxy does not lead to OnionHop. Type 127.0.0.1:9050 into your browser.")]
    [InlineData(ConnectionNotices.SystemProxyTakenAway, "Another program has changed the system proxy. Type 127.0.0.1:9050 into your browser.")]
    [InlineData(ConnectionNotices.NoDesktop, "This desktop has no system proxy. Type 127.0.0.1:9050 into your browser.")]
    public void Why_the_browser_does_not_come_to_us_is_said(ConnectionNotices notices, string sentence)
    {
        var home = Homes.Show(Homes.Connected() with { SystemProxyOn = false, Notices = notices });

        Assert.Equal(("Only apps you set up yourself use Tor", sentence, "Everything else connects without Tor."), (home.Headline, home.Sentence, home.Note));
        Assert.Equal(["New Identity", "Show the address"], home.Buttons.Select(button => button.Text));
    }

    [Fact]
    public void A_chosen_exit_that_is_gone_is_said_as_long_as_another_one_is_used()
    {
        var home = Homes.Show(Homes.Connected() with { Notices = ConnectionNotices.OtherExit });

        Assert.Equal(("Only your browser goes through Tor", "Your exit relay is not available. Tor uses another one for now."), (home.Headline, home.Sentence));
    }

    /// <summary>The engine keeps the promise of the block only as long as it stands in one piece.</summary>
    [Fact]
    public void A_block_with_a_hole_is_told_in_every_state()
    {
        var hurt = Homes.Connected(All) with { Notices = ConnectionNotices.BlockDamaged };
        var settings = Homes.Settings(CoverageMode.Computer);

        Assert.Equal(Hole, Homes.Show(hurt, settings).Sentence);
        Assert.EndsWith(Hole, Homes.Show(hurt with { State = Snapshots.Reconnecting.State }, settings).Sentence, StringComparison.Ordinal);

        foreach (var state in new[] { Snapshots.Off.State, Homes.Failed(ReasonCode.EngineStopped).State })
        {
            var home = Homes.Show(hurt with { State = state, Tunnel = TunnelCarrying.NotApplicable }, settings);
            Assert.EndsWith(Hole, home.Sentence, StringComparison.Ordinal);
            Assert.Equal("", home.Note);
            Assert.Contains(home.Buttons, button => button.Action == HomeAction.ReleaseTraffic);
        }
    }

    /// <summary>The program of the tunnel has ended and is started again. Until then no program gets to Tor, and everybody knows it.</summary>
    [Theory]
    [InlineData(CoverageMode.Computer, true, "Nothing leaves without Tor.")]
    [InlineData(CoverageMode.Computer, false, "Everything connects without Tor.")]
    [InlineData(CoverageMode.Apps, true, "Other apps connect without Tor.")]
    [InlineData(CoverageMode.Apps, false, "Everything connects without Tor.")]
    public void Without_its_tunnel_a_connection_is_not_called_unsure(CoverageMode mode, bool isBlocked, string note)
    {
        var now = Homes.Connected(mode == CoverageMode.Apps ? new Coverage.SomeApps(Homes.Apps) : All) with { Tunnel = TunnelCarrying.No, TrafficBlocked = isBlocked };

        var home = Homes.Show(now, Homes.Settings(mode));

        Assert.Equal(("Your apps do not go through Tor right now", "OnionHop gets the tunnel going again.", note), (home.Headline, home.Sentence, home.Note));
        Assert.Equal((true, false, StartLook.Working), (home.IsWarm, home.Route.IsCertain, home.Start.Look));
        Assert.Equal(["New Identity", "Refresh IP"], home.Buttons.Select(button => button.Text));
    }

    /// <summary>Green would say that something is protected, and nothing is.</summary>
    [Fact]
    public void While_no_app_uses_Tor_nothing_looks_protected()
    {
        var none = new Coverage.SomeApps([Homes.App("game.exe", TrafficPath.Blocked)]);

        var home = Homes.Show(Homes.Connected(none), Homes.Settings(CoverageMode.Apps));

        Assert.Equal(("No app goes through Tor yet", "Choose them on the page Apps.", "Everything connects without Tor."), (home.Headline, home.Sentence, home.Note));
        Assert.Equal((false, false, StartLook.Working), (home.IsWarm, home.Route.IsCertain, home.Start.Look));
    }

    [Fact]
    public void Rules_for_websites_that_need_the_tunnel_are_not_silently_left_out()
    {
        var facts = Homes.Facts with { Unused = [new UnusedSetting(SettingsRegistry.Sites, WhyUnused.NeedsTunnel)] };

        Assert.Equal("Other apps connect without Tor. Your website rules do not count in this mode.", Homes.Show(Homes.Connected(), facts: facts).Note);
        Assert.Equal("", Homes.Show(Snapshots.Off, facts: facts).Note);

        // On the way out of the tunnel they still count for a moment.
        Assert.DoesNotContain("do not count", Homes.Show(Homes.Connected(new Coverage.WholeComputer([])), facts: facts).Note, StringComparison.Ordinal);

        var others = Homes.Facts with { Unused = [new UnusedSetting(SettingsRegistry.TryFirst, WhyUnused.WayIsChosen)] };
        Assert.Equal("Other apps connect without Tor.", Homes.Show(Homes.Connected(), facts: others).Note);
    }

    /// <summary>With ArtiHop each page can come out somewhere else, so one address would be a wrong one for the next page.</summary>
    [Fact]
    public void ArtiHop_does_not_tell_where_it_comes_out()
    {
        var arti = Homes.Connected() with { Route = RouteInfo.Unknown with { Knowledge = RouteKnowledge.EngineDoesNotTell }, State = new ConnectionState.Connected(Homes.Noon, Homes.Snowflake, null) };

        var home = Homes.Show(arti, facts: Homes.Facts with { Address = new AddressFacts(IsOpen: true) });

        Assert.Equal("Websites see another address, not yours. ArtiHop does not tell which one, and it can change.", home.Sentence);
        Assert.Equal(("Address not known", "ArtiHop does not tell it", false), (home.Address.Text, home.Address.Hint, home.Address.CanAsk));
        var refresh = home.Buttons.Single(button => button.Action == HomeAction.LookUpAddress);
        Assert.Equal((false, "ArtiHop does not tell it"), (refresh.CanPress, refresh.Tip));

        // It is chosen, and the engine before it still runs.
        Assert.False(HomeAddress.CanAsk(new HomeCase(Homes.Connected(), Homes.Settings().With(SettingsRegistry.Engine, TorEngineKind.ArtiHop), Homes.Facts)));
    }

    /// <summary>Nothing can close it yet (step 23), and the sentence says what to do.</summary>
    [Fact]
    public void No_button_promises_to_close_an_old_version()
    {
        var home = Homes.Show(Homes.Failed(ReasonCode.OldVersionRunning));

        Assert.Equal(["Try again"], home.Buttons.Select(button => button.Text));
        Assert.EndsWith("Close it first.", home.Sentence, StringComparison.Ordinal);
    }
}
