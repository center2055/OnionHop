using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>What the connection has to say besides its state, and what Home makes of it.</summary>
public sealed class HomeNoticesTests
{
    private const string Hole = "A part of the block is missing, so something may get past Tor.";

    private const string Outside = "Your apps were online without Tor for a moment. Restart them, so that nothing stays without it.";

    private const string ForeignProxy = "Another proxy in your system can lead apps past Tor. Better switch it off.";

    private const string OldApps = "Apps opened before may still run without Tor: restart them.";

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

    /// <summary>None of them may be silent, and each says what the user can do or what it means.</summary>
    [Theory]
    [InlineData(ConnectionNotices.ForeignProxy, ForeignProxy, "")]
    [InlineData(ConnectionNotices.NoIpv6InTunnel, "Your system lets the tunnel use only IPv4. Most websites open all the same.", "")]
    [InlineData(ConnectionNotices.WereOutside, Outside, "")]
    [InlineData(ConnectionNotices.OldConnections, "Websites see the address of the exit, not yours.", OldApps)]
    [InlineData(ConnectionNotices.WereOutside | ConnectionNotices.OldConnections, Outside, "")]
    public void What_a_tunnel_does_not_hold_is_said(ConnectionNotices notices, string sentence, string note)
    {
        var home = Homes.Show(Homes.Connected(All) with { Notices = notices }, Homes.Settings(CoverageMode.Computer));

        Assert.Equal((sentence, note), (home.Sentence, home.Note));
    }

    [Fact]
    public void Of_many_notices_the_worst_two_are_said_and_in_the_doubt_about_the_tunnel_the_worst_one()
    {
        var many = Homes.Connected(All) with { Notices = ConnectionNotices.NoIpv6InTunnel | ConnectionNotices.ForeignProxy | ConnectionNotices.WereOutside };
        var settings = Homes.Settings(CoverageMode.Computer);

        Assert.Equal($"{Outside} {ForeignProxy}", Homes.Show(many, settings).Sentence);
        Assert.Equal($"OnionHop cannot tell if your apps go through Tor. {Outside}", Homes.Show(many with { Tunnel = TunnelCarrying.NotSure }, settings).Sentence);
    }

    [Fact]
    public void Apps_that_were_open_before_are_said_behind_those_that_go_past_Tor_and_only_as_long_as_the_tunnel_stands()
    {
        var some = Homes.Connected(new Coverage.SomeApps(Homes.Apps)) with { Notices = ConnectionNotices.OldConnections };
        var settings = Homes.Settings(CoverageMode.Apps);

        Assert.Equal($"Other apps connect without Tor. {OldApps}", Homes.Show(some, settings).Note);
        Assert.Equal($"Other apps connect without Tor. {OldApps}", Homes.Show(some with { State = Snapshots.Reconnecting.State }, settings).Note);
        Assert.Equal("Everything connects without Tor.", Homes.Show(some with { Tunnel = TunnelCarrying.No }, settings).Note);
        Assert.Equal("", Homes.Show(some with { State = Snapshots.Off.State, Tunnel = TunnelCarrying.NotApplicable }, settings).Note);
    }

    /// <summary>Measured (E2, E5): a program that ties itself to the network adapter gets past the tunnel, and only the block stops it.</summary>
    [Theory]
    [InlineData(CoverageMode.Computer)]
    [InlineData(CoverageMode.Apps)]
    public void Without_the_block_nobody_is_promised_that_every_program_goes_through_Tor(CoverageMode mode)
    {
        var settings = Homes.Settings(mode);

        Assert.Contains("can get past Tor, such as some torrent programs and calls in a browser", Homes.Show(Homes.Connected(All), settings.With(SettingsRegistry.Block, false)).Protection.Hint, StringComparison.Ordinal);
        Assert.Equal("Your computer goes through Tor", Homes.Show(Homes.Connected(All), Homes.Settings(CoverageMode.Computer).With(SettingsRegistry.Block, false)).Headline);
    }

    /// <summary>It says for whom it counts. The programs that are not chosen go past Tor on purpose.</summary>
    [Theory]
    [InlineData(CoverageMode.Computer, "Kill switch. Nothing leaves without Tor by accident.")]
    [InlineData(CoverageMode.Apps, "Kill switch. Your Tor apps never go out without Tor by accident.")]
    public void The_switch_of_the_block_says_what_it_keeps(CoverageMode mode, string hint) =>
        Assert.Equal((hint, true, true), Homes.Show(Snapshots.Off, Homes.Settings(mode).With(SettingsRegistry.Block, true)).Protection is var it ? (it.Hint, it.IsOn, it.CanChange) : default);

    [Fact]
    public void A_wish_for_a_tunnel_that_cannot_be_had_yet_says_what_is_missing()
    {
        var facts = Homes.Facts with { System = SystemKind.MacOS, NotTaken = ReasonCode.NotInThisVersion };

        var home = Homes.Show(Homes.Connected(), Homes.Settings(CoverageMode.Computer), facts: facts);

        // The switch belongs to what goes on.
        Assert.Equal(("“Whole computer” comes in a later version. The connection goes on as before.", false), (home.Sentence, home.Protection.IsBlock));
    }

    /// <summary>The helper has put the missing part back at once. Something can have got out all the same, and the user has to know.</summary>
    [Fact]
    public void A_hole_that_is_closed_again_is_told_as_long_as_the_block_stands()
    {
        const string WasOpen = "A part of the block was missing for a moment, so something may have got past Tor.";
        var on = Homes.Connected(All) with { TrafficBlocked = true, Notices = ConnectionNotices.BlockWasDamaged };
        var settings = Homes.Settings(CoverageMode.Computer);

        Assert.Equal(("Your whole computer goes through Tor", WasOpen), Homes.Show(on, settings) is var now ? (now.Headline, now.Sentence) : default);
        Assert.Equal(Hole, Homes.Show(on with { TrafficBlocked = false, Notices = on.Notices | ConnectionNotices.BlockDamaged }, settings).Sentence);
        foreach (var state in new[] { Snapshots.Off.State, Homes.Failed(ReasonCode.EngineStopped).State })
        {
            Assert.EndsWith(WasOpen, Homes.Show(on with { State = state, Tunnel = TunnelCarrying.NotApplicable }, settings).Sentence, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Such a block closes the looking up of names for all programs, because Windows does it for them. Whoever sees his other
    /// programs load nothing has to find out why.
    /// </summary>
    [Fact]
    public void A_block_for_some_apps_that_stands_alone_says_that_the_others_find_no_websites()
    {
        const string NoNames = "Other apps connect without Tor, but cannot look up websites now.";
        var left = Snapshot.Off with { TrafficBlocked = true, BlocksOnlyApps = true };

        // What is chosen by now says nothing about a block from before.
        foreach (var mode in Enum.GetValues<CoverageMode>())
        {
            var home = Homes.Show(left, Homes.Settings(mode));
            Assert.Equal(("Your Tor apps are blocked", "They stay blocked until you connect or restore the internet.", NoNames), (home.Headline, home.Sentence, home.Note));
            Assert.Equal(["Restore internet"], home.Buttons.Select(button => button.Text));
        }

        var failed = Homes.Failed(ReasonCode.TunnelStopped) with { Coverage = new Coverage.SomeApps(Homes.Apps), TrafficBlocked = true, BlocksOnlyApps = true };
        Assert.Equal(NoNames, Homes.Show(failed, Homes.Settings(CoverageMode.Apps)).Note);

        // The tunnel looks them up for everybody.
        Assert.DoesNotContain(NoNames, Homes.Show(Homes.Connected(new Coverage.SomeApps(Homes.Apps)) with { TrafficBlocked = true, BlocksOnlyApps = true }, Homes.Settings(CoverageMode.Apps)).Note, StringComparison.Ordinal);
    }

    /// <summary>Connected or not, nothing but Tor gets out then (#94).</summary>
    [Fact]
    public void With_Tor_only_mode_nothing_is_said_to_go_past_Tor()
    {
        var off = Homes.Show(Snapshots.Off with { TorOnly = TorOnlyState.On });
        Assert.Equal(("Only Tor can reach the internet", "Tor-only mode is on, so apps load nothing until you connect. Windows still looks up names of websites.", ""), (off.Headline, off.Sentence, off.Note));

        // Names still leave without a tunnel.
        const string Closed = "Without Tor, apps load nothing.";
        Assert.All([Snapshots.Connecting, Homes.Connected()], now => Assert.Equal(Closed, Homes.Show(now with { TorOnly = TorOnlyState.On }).Note));
        var failed = Homes.Show(Snapshots.Failed with { TorOnly = TorOnlyState.On });
        Assert.EndsWith("so apps load nothing until you connect. Windows still looks up names of websites.", failed.Sentence, StringComparison.Ordinal);
        Assert.Equal(Closed, failed.Note);

        // Also with a block that is switched off nothing gets out while the tunnel is away.
        var away = Homes.Show(Homes.In(new ConnectionState.Reconnecting(new Reason(ReasonCode.TunnelStopped), null, null)) with { Coverage = All, Tunnel = TunnelCarrying.No, TorOnly = TorOnlyState.On }, Homes.Settings(CoverageMode.Computer));
        Assert.Equal(("Your computer is offline until Tor is back", Closed), (away.Headline, away.Note));

        // The rules of the user that lead something past Tor do not count then.
        var direct = Homes.Settings(CoverageMode.Computer).With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)]);
        var all = Homes.Show(Homes.Connected(All) with { TrafficBlocked = true, TorOnly = TorOnlyState.On }, direct);
        Assert.Equal(("Your whole computer goes through Tor", "Tor-only mode is on, so nothing is left out.", "Nothing leaves without Tor."), (all.Headline, all.Sentence, all.Note));
    }

    /// <summary>Without a connection every other program is offline then, and only the switch on another page ends that.</summary>
    [Fact]
    public void While_Tor_only_mode_keeps_the_computer_offline_a_button_leads_to_its_switch()
    {
        var failed = Homes.Failed(ReasonCode.NothingAnswered);
        var left = failed with { CleanUpNeeded = true, RepairNeeded = true };

        Assert.Equal(["New Identity", "Tor-only mode"], ButtonsOf(Snapshots.Off));
        Assert.Equal([Homes.Show(failed).Buttons[0].Text, "Tor-only mode"], ButtonsOf(failed));
        Assert.Equal(["Repair", "Tor-only mode"], ButtonsOf(left));

        // The block comes first. While Tor carries, nobody is offline.
        Assert.Equal(["Restore internet"], ButtonsOf(Snapshots.Off with { TrafficBlocked = true }));
        Assert.DoesNotContain("Tor-only mode", ButtonsOf(failed with { TrafficBlocked = true }));
        Assert.DoesNotContain("Tor-only mode", ButtonsOf(Homes.Connected()));

        static IEnumerable<string> ButtonsOf(Snapshot now) => Homes.Show(now with { TorOnly = TorOnlyState.On }).Buttons.Select(button => button.Text);
    }

    /// <summary>It was switched on, and by now somebody has changed the firewall. Nobody may rely on it any more.</summary>
    [Fact]
    public void A_Tor_only_mode_that_does_not_hold_is_told()
    {
        const string Open = "Tor-only mode is on, but by now the Windows firewall lets other apps out.";

        var off = Homes.Show(Snapshots.Off with { TorOnly = TorOnlyState.Damaged });
        Assert.Equal(("Your traffic is not going through Tor", Open, "Tor-only mode"), (off.Headline, off.Sentence, off.Buttons[1].Text));
        var on = Homes.Show(Homes.Connected() with { TorOnly = TorOnlyState.Damaged });
        Assert.Equal((Open, "Other apps connect without Tor."), (on.Sentence, on.Note));
    }

    /// <summary>The lists come with step 22. Until then such a site goes through Tor like all others, so nothing may say that it goes past it.</summary>
    [Fact]
    public void Rules_that_need_a_list_are_said_to_do_nothing_yet()
    {
        const string Later = "Your rules for whole countries and kinds of websites do nothing yet.";
        var settings = Homes.Settings(CoverageMode.Computer).With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Country, "ir", TrafficPath.Direct)]).With(SettingsRegistry.MyCountryDirect, true).With(SettingsRegistry.BridgeCountry, "IR");
        var facts = Homes.Facts with { Unused = [new UnusedSetting(SettingsRegistry.Sites, WhyUnused.ListsComeLater)] };

        var home = Homes.Show(Homes.Connected(All), settings, facts: facts);
        Assert.Equal(("Your computer goes through Tor", Later, ""), (home.Headline, home.Sentence, home.Note));

        // A single website needs no list.
        var one = Homes.Show(Homes.Connected(All), settings.With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)]), facts: facts);
        Assert.Equal(("Your computer uses Tor, except for some websites", Later), (one.Headline, one.Sentence));

        // With the browser alone another sentence says that they do not count.
        Assert.DoesNotContain(Later, Homes.Show(Homes.Connected(), facts: facts).Sentence, StringComparison.Ordinal);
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
    [InlineData(CoverageMode.Apps, true, "Other apps connect without Tor, but cannot look up websites now.")]
    [InlineData(CoverageMode.Apps, false, "Everything connects without Tor.")]
    public void Without_its_tunnel_a_connection_is_not_called_unsure(CoverageMode mode, bool isBlocked, string note)
    {
        var now = Homes.Connected(mode == CoverageMode.Apps ? new Coverage.SomeApps(Homes.Apps) : All) with { Tunnel = TunnelCarrying.No, TrafficBlocked = isBlocked, BlocksOnlyApps = isBlocked && mode == CoverageMode.Apps };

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
