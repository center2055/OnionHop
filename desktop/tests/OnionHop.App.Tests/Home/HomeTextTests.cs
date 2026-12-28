using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Start;
using OnionHop.App.Tests.Shell;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>What Home says. The words are those of the drawing in English, and every state and reason has them.</summary>
public sealed class HomeTextTests
{
    private static readonly IReadOnlyList<string> Languages = ["en", "de", "fa"];

    private static readonly Coverage Two = new Coverage.SomeApps(Homes.Apps), All = new Coverage.WholeComputer([]);

    public static TheoryData<ReasonCode, string> ReasonsAndLanguages =>
        [.. from code in Enum.GetValues<ReasonCode>() where code != ReasonCode.Canceled from language in Languages select (code, language)];

    public static TheoryData<string, Snapshot, CoverageMode> States => new()
    {
        { "Your traffic is not going through Tor / Ready. Press Connect to start.", Snapshots.Off, CoverageMode.Browser },
        { "Please choose Yes / Windows asks if OnionHop may change the network. If you do not see the question, look in the taskbar.", Snapshots.NeedsPermission, CoverageMode.Computer },
        { "Getting Tor ready / On filtered networks this can take a few minutes.", Snapshots.Preparing, CoverageMode.Browser },
        { "Loading the relay list, 48% / On filtered networks this can take a few minutes.", Snapshots.Connecting, CoverageMode.Browser },
        { "Building your route / Making sure websites load through Tor.", Snapshots.Checking, CoverageMode.Browser },
        { "Only your browser goes through Tor / Websites see the address of the exit, not yours.", Homes.Connected(), CoverageMode.Browser },
        { "Only 2 apps go through Tor / Websites see the address of the exit, not yours.", Homes.Connected(Two), CoverageMode.Apps },
        { "Your whole computer goes through Tor / Websites see the address of the exit, not yours.", Homes.Connected(All) with { TrafficBlocked = true }, CoverageMode.Computer },
        { "Your computer goes through Tor / Websites see the address of the exit, not yours.", Homes.Connected(All), CoverageMode.Computer },
        { "Do not rely on Tor right now / OnionHop cannot tell if your apps go through Tor.", Homes.Connected(All) with { Tunnel = TunnelCarrying.NotSure }, CoverageMode.Computer },
        { "Your browser is offline until Tor is back / The connection was lost. OnionHop tries again by itself.", Away(new Coverage.Browser(), isBlocked: false), CoverageMode.Browser },
        { "The internet is blocked until Tor is back / The connection was lost. OnionHop tries again by itself.", Away(All, isBlocked: true), CoverageMode.Computer },
        { "Your computer is offline until Tor is back / The connection was lost. OnionHop tries again by itself.", Away(All, isBlocked: false), CoverageMode.Computer },
        { "There is no internet right now / OnionHop connects as soon as it is back.", Snapshots.NoInternet, CoverageMode.Browser },
        { "Putting your network settings back / ", Snapshots.Disconnecting, CoverageMode.Browser },
        { "No bridge answered / This network may block Tor. New bridges often help.", Homes.Failed(ReasonCode.NothingAnswered, Tried(Homes.Snowflake)), CoverageMode.Browser },
        { "The internet is blocked / It stays blocked until you connect or restore it.", Snapshot.Off with { TrafficBlocked = true }, CoverageMode.Computer },
        { "Old settings were left over / OnionHop could not put your network settings back.", Snapshot.Off with { CleanUpNeeded = true }, CoverageMode.Browser },
        { "Old settings were left over / A part of the tunnel is still on this computer. “Repair” takes it away and needs admin rights.", Snapshot.Off with { CleanUpNeeded = true, RepairNeeded = true }, CoverageMode.Computer },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void Every_state_says_what_is_true_and_what_follows_from_it(string expected, Snapshot now, CoverageMode mode)
    {
        var home = Homes.Show(now, Homes.Settings(mode));

        Assert.Equal(expected, $"{home.Headline} / {home.Sentence}");
    }

    [Fact]
    public void No_state_is_forgotten()
    {
        var states = typeof(ConnectionState).GetNestedTypes().Where(type => type.IsSubclassOf(typeof(ConnectionState)));

        Assert.Empty(states.Except(States.Select(row => row.Data.Item2.State.GetType())));
    }

    /// <summary>#73: the page answers whether somebody is protected, so nothing else may ever look like it.</summary>
    [Fact]
    public void Only_a_certain_connection_looks_like_one()
    {
        foreach (var row in States)
        {
            var (_, now, mode) = row.Data;
            var home = Homes.Show(now, Homes.Settings(mode));
            var isCertain = now is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.NotApplicable or TunnelCarrying.Yes };

            Assert.Equal((isCertain, isCertain), (home.Route.IsCertain, home.Start.Look == StartLook.Protected));
        }
    }

    [Theory]
    [MemberData(nameof(ReasonsAndLanguages))]
    public void Every_reason_has_a_headline_a_sentence_and_the_buttons_of_the_table(ReasonCode code, string language)
    {
        var settings = Homes.Settings().With(SettingsRegistry.ExitCountry, "IS").With(SettingsRegistry.UpstreamAddress, new ProxyAddress("127.0.0.1", 1080));

        var home = Homes.Show(Homes.Failed(code, Tried(Homes.Snowflake)), settings, language);

        // Nothing can close an OnionHop 3 yet.
        var steps = ReasonTable.Of(code).NextSteps.Remove(NextStep.CloseOldVersion);
        Assert.All(new[] { home.Headline, home.Sentence }, text => Assert.True(text.Length > 5 && !text.Contains("reason.", StringComparison.Ordinal) && !text.Contains("explain.", StringComparison.Ordinal) && !text.Contains('{'), text));
        Assert.Equal(Math.Min(2, steps.Length), home.Buttons.Length);
        Assert.All(home.Buttons, button => Assert.False(button.Text.Contains("button.", StringComparison.Ordinal), button.Text));
        Assert.Equal((true, true), (home.IsWarm, home.Buttons[0].IsNext));
        var place = (int)ReasonTable.Of(code).BreaksAt!;
        Assert.Equal(place is >= 1 and <= 3 ? [place] : [], home.Route.Boxes.Where(box => box.IsWarm).Select(box => box.Place));
    }

    [Fact]
    public void Every_step_of_the_table_has_a_button_of_its_own()
    {
        var texts = Texts.Of(Language.English);
        var home = new HomeCase(Snapshots.Off, Homes.Settings(), Homes.Facts);

        var buttons = Enum.GetValues<NextStep>().Select(step => HomeButtons.Of(step, home, texts).Text).ToList();

        // A country of the exit and one of the first relay are chosen with the same word.
        Assert.Equal(buttons.Count - 1, buttons.Distinct().Count());
    }

    [Theory]
    [InlineData(ReasonCode.ClockWrong, "Tor needs the right time.", "Set the clock", null)]
    [InlineData(ReasonCode.NoRightsHere, "or use Tor only for the browser.", "Copy the command", "Only my browser this time")]
    [InlineData(ReasonCode.ConfigRefused, "The report says which one it was.", "Copy report", "Try again")]
    [InlineData(ReasonCode.CountryHasNoExit, "You chose: Iceland. Take another one or let Tor choose.", "Choose another country", "Use any country")]
    [InlineData(ReasonCode.PinnedFirstRelayUnavailable, "You chose: Norway. Take another one or let Tor choose.", "Choose another country", "Use any relay")]
    public void The_buttons_do_what_the_sentence_says(ReasonCode code, string sentence, string first, string? second)
    {
        var home = Homes.Show(Homes.Failed(code), Homes.Settings().With(SettingsRegistry.ExitCountry, "IS").With(SettingsRegistry.EntryCountry, "NO"));

        Assert.EndsWith(sentence, home.Sentence, StringComparison.Ordinal);
        Assert.Equal(second is null ? [first] : [first, second], home.Buttons.Select(button => button.Text));
    }

    [Theory]
    [InlineData(ReasonCode.NothingAnswered, "No relay answered")]
    [InlineData(ReasonCode.NoConnectionToBridge, "No relay can be reached")]
    [InlineData(ReasonCode.HandshakeNotFinished, "The relay answered, then stopped")]
    public void Nobody_reads_about_bridges_who_has_used_none(ReasonCode code, string headline)
    {
        Assert.Equal(headline, Homes.Show(Homes.Failed(code, Tried(Way.Direct))).Headline);
        Assert.Contains("ridge", Homes.Show(Homes.Failed(code, Tried(Way.Direct), Tried(Homes.Snowflake))).Headline, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sentence_names_what_the_user_has_chosen()
    {
        var settings = Homes.Settings()
            .With(SettingsRegistry.ExitCountry, "IS")
            .With(SettingsRegistry.EntryCountry, "NO")
            .With(SettingsRegistry.ExitRelay, "ABCDEF0123456789ABCDEF0123456789ABCDEF01")
            .With(SettingsRegistry.SocksPort, 9150)
            .With(SettingsRegistry.UpstreamAddress, new ProxyAddress("192.0.2.9", 1080));

        Assert.Equal("You chose: Iceland. Take another one or let Tor choose.", Said(ReasonCode.CountryHasNoExit).Sentence);
        Assert.Equal("You chose: Norway. Take another one or let Tor choose.", Said(ReasonCode.PinnedFirstRelayUnavailable).Sentence);
        Assert.Equal("Tor does not list ABCDEF01 at the moment.", Said(ReasonCode.PinnedExitUnavailable).Sentence);
        Assert.Equal("Port 9150 is in use", Said(ReasonCode.PortBusy).Headline);
        Assert.Equal("Tor should go through 192.0.2.9:1080, but nothing is there.", Said(ReasonCode.UpstreamProxyFailed).Sentence);
        Assert.Equal("Tor was found, but loading stopped at 34%.", Said(ReasonCode.DownloadStalled).Sentence);

        HomeUi Said(ReasonCode code) => Homes.Show(Homes.Failed(code, Tried(Homes.Snowflake, 34)), settings);
    }

    /// <summary>Such a wish fails before anything was tried, so nobody knows whether the proxy answers.</summary>
    [Fact]
    public void A_proxy_that_does_not_fit_is_not_called_silent()
    {
        var https = Homes.Settings().With(SettingsRegistry.UpstreamType, UpstreamProxyType.Https).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("192.0.2.9", 8080));

        Assert.Equal("Look at its address, name and password.", Homes.Show(Homes.Failed(ReasonCode.UpstreamProxyFailed), https).Sentence);
        Assert.StartsWith("Snowflake cannot", Homes.Show(Homes.Failed(ReasonCode.UpstreamProxyFailed), https.With(SettingsRegistry.Bridges, BridgeUse.Snowflake)).Sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void After_a_failure_the_sentence_says_what_stays_blocked()
    {
        var failed = Homes.Failed(ReasonCode.NothingAnswered, Tried(Homes.Snowflake)) with { TrafficBlocked = true };

        var (computer, apps) = (Homes.Show(failed, Homes.Settings(CoverageMode.Computer)), Homes.Show(failed, Homes.Settings(CoverageMode.Apps)));

        Assert.EndsWith("The internet stays blocked.", computer.Sentence, StringComparison.Ordinal);
        Assert.EndsWith("Your Tor apps stay offline.", apps.Sentence, StringComparison.Ordinal);
        Assert.Equal(["Ask Tor for bridges", "Restore internet"], computer.Buttons.Select(button => button.Text));
        Assert.Equal(["Restore internet", "Try again"], Homes.Show(Homes.Failed(ReasonCode.NothingGetsOut) with { TrafficBlocked = true }, Homes.Settings(CoverageMode.Computer)).Buttons.Select(button => button.Text));
    }

    [Fact]
    public void Repair_stands_first_when_something_could_not_be_put_back()
    {
        var home = Homes.Show(Homes.Failed(ReasonCode.EngineStopped) with { CleanUpNeeded = true });

        Assert.Equal(("OnionHop could not put your network settings back.", "Repair"), (home.Sentence, home.Buttons[0].Text));
        Assert.Equal(["Repair"], Homes.Show(Snapshot.Off with { CleanUpNeeded = true }).Buttons.Select(button => button.Text));
    }

    /// <summary>The reason itself has that button too, and nobody needs it twice.</summary>
    [Fact]
    public void What_could_not_be_undone_can_be_repaired_once()
    {
        foreach (var isLeft in new[] { true, false })
        {
            var home = Homes.Show(Homes.Failed(ReasonCode.NotUndone) with { CleanUpNeeded = isLeft, RepairNeeded = isLeft });

            Assert.Equal(("Not everything could be put back", "A part of the tunnel is still on this computer. “Repair” takes it away and needs admin rights."), (home.Headline, home.Sentence));
            Assert.Equal(["Repair", "Copy report"], home.Buttons.Select(button => button.Text));
        }
    }

    /// <summary>The block is on from the start, so on Windows the first connect with a tunnel ends here until it is switched off.</summary>
    [Theory]
    [InlineData(SystemKind.Windows, "This preview cannot block the internet yet", "Switch off “Block the internet if Tor drops” below, then connect again.")]
    [InlineData(SystemKind.MacOS, "This preview cannot do that yet", "Apps and the whole computer need the tunnel, which comes later. Your browser can use Tor now.")]
    public void What_this_version_cannot_do_is_called_by_its_name(SystemKind system, string headline, string sentence)
    {
        var home = Homes.Show(Homes.Failed(ReasonCode.NotInThisVersion), Homes.Settings(CoverageMode.Computer), facts: Homes.Facts with { System = system });

        Assert.Equal((headline, sentence), (home.Headline, home.Sentence));
        Assert.Equal(["Only my browser this time"], home.Buttons.Select(button => button.Text));
    }

    /// <summary>Whoever wanted the block has to know that there is none here, what that means and what to do about it.</summary>
    [Fact]
    public void A_Linux_that_can_block_nothing_says_what_that_means_and_shows_the_switch()
    {
        var settings = Homes.Settings(CoverageMode.Computer);
        var facts = Homes.Facts with { System = SystemKind.Linux };
        var home = Homes.Show(Homes.Failed(ReasonCode.NoFirewallTool), settings, facts: facts);
        Assert.Equal(("Nothing can be blocked here", "Programs could get past Tor. Install nftables, or switch off “Block the internet if Tor drops” below."), (home.Headline, home.Sentence));
        Assert.Equal((true, true), (home.Protection.IsBlock, home.Protection.CanChange));

        var on = Homes.Show(Homes.Connected(), settings, facts: facts with { NotTaken = ReasonCode.NoFirewallTool });
        Assert.Equal(("Nothing can be blocked here. The connection goes on as before.", true), (on.Sentence, on.Protection.IsBlock));
    }

    /// <summary>The block also stands while connected. It must not make a good connection look like a broken one.</summary>
    [Fact]
    public void While_connected_nobody_hears_of_the_block()
    {
        var with = Homes.Show(Homes.Connected(All) with { TrafficBlocked = true }, Homes.Settings(CoverageMode.Computer));
        var without = Homes.Show(Homes.Connected(All), Homes.Settings(CoverageMode.Computer));

        Assert.Equal((without.Route.IsCertain, without.Note), (with.Route.IsCertain, with.Note));
        Assert.Equal(["New Identity", "Refresh IP"], with.Buttons.Select(button => button.Text));
    }

    [Theory]
    [InlineData(TrafficPath.Tor, "Your whole computer goes through Tor", "")]
    [InlineData(TrafficPath.Blocked, "Your whole computer goes through Tor", "")]
    [InlineData(TrafficPath.Direct, "Your computer uses Tor, except for some apps", "Some apps connect without Tor.")]
    public void A_program_that_goes_past_Tor_is_said(TrafficPath path, string headline, string note)
    {
        var home = Homes.Show(Homes.Connected(new Coverage.WholeComputer([Homes.App("game.exe", path)])) with { TrafficBlocked = true }, Homes.Settings(CoverageMode.Computer));

        Assert.Equal((headline, note), (home.Headline, home.Note));
    }

    [Fact]
    public void Websites_that_go_past_Tor_are_said_too()
    {
        var settings = Homes.Settings(CoverageMode.Computer).With(SettingsRegistry.MyCountryDirect, true);

        Assert.Equal("Your whole computer goes through Tor", Homes.Show(Homes.Connected(All) with { TrafficBlocked = true }, settings).Headline);
        var home = Homes.Show(Homes.Connected(All), settings.With(SettingsRegistry.BridgeCountry, "IR"));
        Assert.Equal(("Your computer uses Tor, except for some websites", "Some websites open without Tor."), (home.Headline, home.Note));

        var both = Homes.Connected(new Coverage.WholeComputer([Homes.App("game.exe", TrafficPath.Direct)]));
        Assert.Equal("Some apps and websites connect without Tor.", Homes.Show(both, settings.With(SettingsRegistry.BridgeCountry, "IR")).Note);
    }

    /// <summary>A program that uses Tor opens these websites without it too, and nobody expects that of "Some apps".</summary>
    [Theory]
    [InlineData(TrafficPath.Direct, "Other apps and some websites connect without Tor.")]
    [InlineData(TrafficPath.Blocked, "Other apps connect without Tor.")]
    public void Websites_that_go_past_Tor_are_said_beside_the_other_apps(TrafficPath path, string note)
    {
        var settings = Homes.Settings(CoverageMode.Apps).With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", path)]);

        Assert.Equal(note, Homes.Show(Homes.Connected(Two), settings).Note);
        Assert.Equal("Other apps connect without Tor.", Homes.Show(Homes.Connected(), settings).Note);
    }

    /// <summary>#73: it was asked for, but the system does not lead browsers to OnionHop, so the page must not say that it does.</summary>
    [Fact]
    public void A_browser_that_does_not_come_to_us_is_not_called_protected()
    {
        var home = Homes.Show(Homes.Connected() with { SystemProxyOn = false, Ports = new LocalPorts(9150, null, []) });

        Assert.Equal("Only apps you set up yourself use Tor", home.Headline);
        Assert.Equal("The system proxy does not lead to OnionHop. Type 127.0.0.1:9150 into your browser.", home.Sentence);
        Assert.Equal(["New Identity", "Show the address"], home.Buttons.Select(button => button.Text));
    }

    [Fact]
    public void A_desktop_without_a_proxy_setting_gets_the_address_to_type_in()
    {
        var home = Homes.Show(Snapshots.Off, facts: Homes.Facts with { HasSystemProxy = false });

        Assert.Equal((false, false), (home.Protection.IsOn, home.Protection.CanChange));
        Assert.Contains("127.0.0.1:9050", home.Protection.Hint, StringComparison.Ordinal);
        Assert.Equal("Only apps you set up yourself use Tor", Homes.Show(Homes.Connected() with { SystemProxyOn = false }, facts: Homes.Facts with { HasSystemProxy = false }).Headline);
    }

    [Fact]
    public void A_long_silence_is_counted_in_minutes()
    {
        var facts = Homes.Facts with { LostSince = Homes.Facts.Now.AddMinutes(-6).AddSeconds(-20) };

        Assert.Equal("No answer for 6 minutes. OnionHop keeps trying by itself.", Homes.Show(Snapshots.Reconnecting, facts: facts).Sentence);
        Assert.Equal("Seit 6 Minuten keine Antwort. OnionHop versucht es von selbst weiter.", Homes.Show(Snapshots.Reconnecting, language: "de", facts: facts).Sentence);
    }

    [Theory]
    [InlineData(SystemKind.Windows, "Please choose Yes")]
    [InlineData(SystemKind.MacOS, "macOS asks for your password")]
    [InlineData(SystemKind.Linux, "Your system asks for the admin password")]
    public void The_question_for_rights_is_explained_in_the_words_of_the_system(SystemKind system, string headline) =>
        Assert.Equal(headline, Homes.Show(Snapshots.NeedsPermission, facts: Homes.Facts with { System = system }).Headline);

    [Fact]
    public void A_new_route_is_said_for_a_moment_and_cannot_be_asked_for_again_meanwhile()
    {
        var home = Homes.Show(Homes.Connected(), facts: Homes.Facts with { News = RouteNews.Taken });

        Assert.Equal("New route. Open connections stay as they are.", home.Sentence);
        Assert.False(home.Buttons.Single(button => button.Action == HomeAction.NewIdentity).CanPress);
        Assert.StartsWith("Tor takes a new route only every ten seconds.", Homes.Show(Homes.Connected(), facts: Homes.Facts with { News = RouteNews.TooSoon }).Sentence, StringComparison.Ordinal);
    }

    /// <summary>An answer that the page takes for "taken" would promise other relays that never came.</summary>
    [Fact]
    public void What_became_of_the_wish_for_a_new_route_is_told_as_the_connection_says_it() => Assert.Equal(
        [RouteNews.Taken, RouteNews.TooSoon, RouteNews.Refused, RouteNews.None],
        new NewRouteResult[] { new NewRouteResult.Taken(), new NewRouteResult.TooSoon(TimeSpan.FromSeconds(4)), new NewRouteResult.NotPossible(null), new NewRouteResult.NotConnected() }.Select(RealConnection.NewsOf));

    [Theory]
    [InlineData("en", "Loading the relay list, 48%")]
    [InlineData("de", "Liste der Relays wird geladen, 48\u00A0%")]
    public void Percent_is_written_as_the_language_does_it(string language, string headline) =>
        Assert.Equal(headline, Homes.Show(Snapshots.Connecting, language: language).Headline);

    private static Attempt Tried(Way way) => Tried(way, 0);

    private static Attempt Tried(Way way, int percent) => Homes.Try(way, AttemptResult.Failed, percent, ReasonCode.NothingAnswered);

    private static Snapshot Away(Coverage coverage, bool isBlocked) => Homes.Connected(coverage) with
    {
        State = new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), null, null), Route = RouteInfo.Unknown, TrafficBlocked = isBlocked,
    };
}
