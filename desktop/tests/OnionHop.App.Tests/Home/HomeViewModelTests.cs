using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.App.Start;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Home;

/// <summary>What the page Home does, in the whole app and with a connection that connects to nothing.</summary>
public sealed class HomeViewModelTests
{
    /// <summary>All but the one that only leads back from a sheet, and those of the page Settings, which SettingsFilesTests presses.</summary>
    public static TheoryData<string> Actions =>
        [.. Enum.GetNames<HomeAction>().Except([nameof(HomeAction.CloseSheet), nameof(HomeAction.TakeOverAgain), nameof(HomeAction.SaveSettings), nameof(HomeAction.UseFile), nameof(HomeAction.DeleteStored)])];

    /// <summary>A button that does nothing is worse than none. Each one is pressed here once, and something has to happen.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(Actions))]
    public async Task Every_button_does_something(string action)
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.Bridges, BridgeUse.Own));

        await PressAsync(bench, Enum.Parse<HomeAction>(action));

        var happened = string.Join(", ", bench.Connection.Calls.Skip(1).Concat(bench.Outside.Opened).Concat(bench.Outside.Asked.Take(1)).Append(bench.Home.Sheet?.Title ?? "").Append(bench.Home.Choices.Open is HomeList.None ? "" : "list").Append(bench.Window.Model.IsHome ? "" : $"{bench.Window.Model.Page}").Append(await bench.Window.Clipboard!.TryGetTextAsync()).Where(part => part?.Length > 0));
        Assert.Equal(
            Enum.Parse<HomeAction>(action) switch
            {
                HomeAction.Connect or HomeAction.ConnectAnyway or HomeAction.OnlyMyBrowser or HomeAction.AnyExit or HomeAction.AnyFirstRelay or HomeAction.ConnectWithNewBridges => "connect",
                HomeAction.NewIdentity => "new route",
                HomeAction.LookUpAddress => "https://api.ipify.org/",
                HomeAction.GetBridges => "Get new bridges",
                HomeAction.AskTor => "ask Tor for DE, Get new bridges",
                HomeAction.LoadLists => "load lists for DE, Get new bridges",
                HomeAction.ReleaseTraffic => "release",
                HomeAction.Repair => "repair",
                HomeAction.CloseOldVersion => "connect, close OnionHop 3",
                HomeAction.ChooseExit or HomeAction.OtherWay => "list",
                HomeAction.OpenBridges => "Bridges",
                HomeAction.OpenRelays => "Relays",
                HomeAction.OpenApps => "Apps",
                HomeAction.ChangePort or HomeAction.ChangeSharing or HomeAction.CheckProxy or HomeAction.OpenTorOnly => "Settings",
                HomeAction.OpenNetworkSettings => "Network",
                HomeAction.OpenClockSettings => "Clock",
                HomeAction.HelpWithScanner => "If a virus scanner stops Tor",
                HomeAction.HelpWithFirewall => "Let the bridge program out",
                HomeAction.HelpWithBrowser => "Set up your browser by hand",
                HomeAction.CopyReport => "Logs",
                _ => "a command",
            },
            happened);
    }

    /// <summary>Each try is another state, and the silence goes on all the time. After a connection it is a new silence.</summary>
    [AvaloniaFact]
    public async Task The_silence_is_counted_from_its_beginning_and_only_once()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        bench.Tell(Snapshots.Reconnecting);
        Wait(6);
        bench.Tell(Homes.In(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), Homes.Try(Way.Direct, AttemptResult.Running, 10), null)));
        Assert.StartsWith("No answer for 6 minutes.", bench.Home.Ui.Sentence, StringComparison.Ordinal);

        bench.Tell(Homes.Connected());
        bench.Tell(Snapshots.Reconnecting);
        Assert.StartsWith("The connection was lost.", bench.Home.Ui.Sentence, StringComparison.Ordinal);
        Wait(2);
        Assert.StartsWith("No answer for 2 minutes.", bench.Home.Ui.Sentence, StringComparison.Ordinal);

        void Wait(int minutes)
        {
            bench.Time.Advance(TimeSpan.FromMinutes(minutes));
            bench.Settle();
        }
    }

    /// <summary>A tunnel that has come back has not shown yet that it carries, and one that was never away is not on its way back.</summary>
    [AvaloniaFact]
    public async Task A_tunnel_that_was_away_is_told_to_be_back_until_it_is_certain_again()
    {
        const string Back = "The tunnel runs again. OnionHop still has to make sure that it leads into Tor.";
        await using var bench = await OpenAsync(Homes.Settings(CoverageMode.Computer));
        var now = Homes.Connected(new Coverage.WholeComputer([]));

        Tell(TunnelCarrying.NotSure);
        Assert.Equal("OnionHop cannot tell if your apps go through Tor.", bench.Home.Ui.Sentence);

        Tell(TunnelCarrying.No);
        Tell(TunnelCarrying.NotSure);
        Assert.Equal(("Do not rely on Tor right now", Back), (bench.Home.Ui.Headline, bench.Home.Ui.Sentence));
        Assert.Equal((false, StartLook.Working), (bench.Home.Ui.Route.IsCertain, bench.Home.Ui.Start.Look));

        // Whatever else is told meanwhile.
        bench.Tell(now with { Tunnel = TunnelCarrying.NotSure, Traffic = new TrafficCount(1, 1) });
        Assert.Equal(Back, bench.Home.Ui.Sentence);

        Tell(TunnelCarrying.Yes);
        Assert.Equal((true, StartLook.Protected), (bench.Home.Ui.Route.IsCertain, bench.Home.Ui.Start.Look));
        Tell(TunnelCarrying.NotSure);
        Assert.Equal("OnionHop cannot tell if your apps go through Tor.", bench.Home.Ui.Sentence);

        void Tell(TunnelCarrying carrying) => bench.Tell(now with { Tunnel = carrying });
    }

    /// <summary>The user has said no to the question for the rights, for example. The button is still there.</summary>
    [AvaloniaFact]
    public async Task A_repair_that_fails_is_written_down_and_can_be_tried_again()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Snapshot.Off with { CleanUpNeeded = true, RepairNeeded = true });
        bench.Connection.NotRepaired = new Reason(ReasonCode.AdminDeclined);

        await PressAsync(bench, HomeAction.Repair);

        Assert.Contains(bench.Log, line => line.Contains(nameof(ReasonCode.AdminDeclined), StringComparison.Ordinal));
        Assert.Equal(["Repair"], bench.Home.Ui.Buttons.Select(button => button.Text));
    }

    /// <summary>Whoever is on a button with the keyboard would lose it, if the page made new ones each second.</summary>
    [AvaloniaFact]
    public async Task While_time_passes_the_buttons_stay_the_same_ones()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        var (buttons, boxes, time) = (bench.Home.Ui.Buttons, bench.Home.Ui.Route.Boxes, bench.Home.Ui.Strip.Cells[0].Value);

        for (var i = 0; i < 61; i++)
        {
            bench.Time.Advance(TimeSpan.FromSeconds(1));
            Stage.Settle();
        }

        Assert.NotEqual(time, bench.Home.Ui.Strip.Cells[0].Value);
        Assert.True(buttons == bench.Home.Ui.Buttons && boxes == bench.Home.Ui.Route.Boxes);
    }

    /// <summary>Whoever hears the row with a screen reader would lose the place in it, if each second made new texts.</summary>
    [AvaloniaFact]
    public async Task While_an_amount_grows_its_text_stays_the_same_one()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected() with { Traffic = new TrafficCount(2_000_000, 0) });
        var downloaded = Text("2 MB");

        bench.Tell(Homes.Connected() with { Traffic = new TrafficCount(7_000_000, 0) });

        Assert.Same(downloaded, Text("7 MB"));

        TextBlock Text(string words) =>
            bench.Window.GetVisualDescendants().OfType<TextBlock>().Single(text => text.IsEffectivelyVisible && text.Text?.Replace('\u00A0', ' ') == words);
    }

    [AvaloniaTheory]
    [InlineData(nameof(RouteNews.Taken), "New route. Open connections stay as they are.")]
    [InlineData(nameof(RouteNews.TooSoon), "Tor takes a new route only every ten seconds.")]
    [InlineData(nameof(RouteNews.Refused), "Tor did not take a new route. The old one stays.")]
    public async Task A_new_route_is_told_for_a_moment(string news, string sentence)
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        bench.Connection.NewRoute = Enum.Parse<RouteNews>(news);

        await PressAsync(bench, HomeAction.NewIdentity);
        Assert.Equal(sentence, bench.Home.Ui.Sentence);

        bench.Time.Advance(HomeViewModel.Moment);
        bench.Settle();
        Assert.Equal("Websites see the address of the exit, not yours.", bench.Home.Ui.Sentence);
    }

    [AvaloniaFact]
    public async Task A_button_that_has_copied_something_says_so_and_keeps_its_word()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Failed(ReasonCode.NoRightsHere));
        var button = bench.Home.Ui.Buttons.Single(button => button.Action == HomeAction.CopyCommand);

        await bench.Home.DoCommand.ExecuteAsync(button);
        var done = bench.Home.Ui.Buttons.Single(button => button.Action == HomeAction.CopyCommand);
        Assert.Equal((true, "Copied", button.Text), (done.IsDone, done.Name, done.Text));
        Assert.Equal("a command", await bench.Window.Clipboard!.TryGetTextAsync());

        bench.Time.Advance(HomeViewModel.Moment);
        bench.Settle();
        Assert.Contains(button, bench.Home.Ui.Buttons);

        bench.IsClipboardHeld = true;
        await bench.Home.DoCommand.ExecuteAsync(button);
        Assert.Contains(button, bench.Home.Ui.Buttons);
    }

    /// <summary>With the switch the proxy of the system goes on and off, and the connection stays.</summary>
    [AvaloniaFact]
    public async Task The_switch_for_the_system_proxy_also_works_while_connected()
    {
        await using var bench = await OpenAsync();
        bench.Home.IsProtected = false;
        bench.Settle();
        Assert.Equal(["clean up"], bench.Connection.Calls);
        bench.Home.IsProtected = true;
        bench.Tell(Homes.Connected());

        bench.Home.IsProtected = false;
        bench.Settle();
        Assert.IsType<Coverage.PortOnly>(bench.Connection.Request!.Coverage);

        bench.Home.IsProtected = true;
        bench.Settle();
        Assert.IsType<Coverage.Browser>(bench.Connection.Request!.Coverage);
        Assert.Equal(["clean up", "apply", "apply"], bench.Connection.Calls);
    }

    [AvaloniaFact]
    public async Task Another_choice_changes_the_connection_that_stands()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());

        bench.Home.Choices.Exit = "SE";
        bench.Settle();
        Assert.Equal(new RelayPin.Country("SE"), bench.Connection.Request!.Route.Exit);

        bench.Home.Choices.Mode = CoverageMode.Computer;
        bench.Settle();
        Assert.IsType<Coverage.WholeComputer>(bench.Connection.Request!.Coverage);
        Assert.Equal("Whole computer", bench.Home.Ui.Mode.Text);
        Assert.Equal(["clean up", "apply", "apply"], bench.Connection.Calls);
    }

    /// <summary>Nothing else on the page would tell why the whole computer is chosen and still only the browser uses Tor.</summary>
    [AvaloniaFact]
    public async Task A_choice_that_the_connection_does_not_take_is_said_until_it_takes_one()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        bench.Connection.WhyNot = _ => new Reason(ReasonCode.HelperDidNotStart);

        bench.Home.Choices.Mode = CoverageMode.Computer;
        bench.Settle();
        Assert.Equal("Only your browser goes through Tor", bench.Home.Ui.Headline);
        Assert.EndsWith("The connection goes on as before.", bench.Home.Ui.Sentence, StringComparison.Ordinal);

        // Only newer choices count, so this says nothing about the connection.
        bench.Connection.WhyNot = _ => new Reason(ReasonCode.Canceled);
        bench.Home.Choices.Exit = "SE";
        bench.Settle();
        Assert.EndsWith("The connection goes on as before.", bench.Home.Ui.Sentence, StringComparison.Ordinal);

        bench.Connection.WhyNot = _ => null;
        bench.Home.Choices.Mode = CoverageMode.Browser;
        bench.Settle();
        Assert.Equal("Websites see the address of the exit, not yours.", bench.Home.Ui.Sentence);
    }

    [AvaloniaFact]
    public async Task Rules_for_websites_that_do_not_count_are_said_as_long_as_the_connection_leaves_them_out()
    {
        await using var bench = await OpenAsync(Homes.Settings().With(SettingsRegistry.Sites, [new SiteRule(SiteKind.Domain, "example.org", TrafficPath.Direct)]));
        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Tell(Homes.Connected());
        Assert.EndsWith("Your website rules do not count in this mode.", bench.Home.Ui.Note, StringComparison.Ordinal);

        bench.Connection.WhyNot = _ => new Reason(ReasonCode.HelperDidNotStart);
        bench.Home.Choices.Mode = CoverageMode.Computer;
        bench.Settle();
        Assert.EndsWith("Your website rules do not count in this mode.", bench.Home.Ui.Note, StringComparison.Ordinal);

        // Another choice goes to the connection without the one that it has refused.
        bench.Connection.WhyNot = _ => null;
        bench.Home.Choices.Exit = "SE";
        bench.Settle();
        Assert.EndsWith("Your website rules do not count in this mode.", bench.Home.Ui.Note, StringComparison.Ordinal);

        bench.Home.Choices.Mode = CoverageMode.Browser;
        bench.Settle();
        bench.Home.Choices.Mode = CoverageMode.Computer;
        bench.Settle();
        Assert.IsType<Coverage.WholeComputer>(bench.Connection.Request!.Coverage);
        Assert.DoesNotContain("do not count", bench.Home.Ui.Note, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task What_the_last_connection_did_not_take_says_nothing_about_the_next_one()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());
        bench.Connection.WhyNot = _ => new Reason(ReasonCode.CountryHasNoExit);
        bench.Home.Choices.Exit = "SE";
        bench.Settle();
        Assert.Equal("No exit in this country right now. The connection goes on as before.", bench.Home.Ui.Sentence);

        bench.Tell(Snapshots.Off);
        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Tell(Homes.Connected());

        Assert.Equal("Websites see the address of the exit, not yours.", bench.Home.Ui.Sentence);
    }

    /// <summary>A way that does not fit is never passed on, and the connection that stands goes on.</summary>
    [AvaloniaFact]
    public async Task A_choice_that_cannot_work_leaves_the_connection_alone()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected());

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.ShareLan, true).With(SettingsRegistry.ShareInterface, "eth7"));
        bench.Settle();

        Assert.Equal(["clean up"], bench.Connection.Calls);
        Assert.Contains(bench.Log, line => line.Contains("ShareAddressGone", StringComparison.Ordinal));
        Assert.EndsWith("The connection goes on as before.", bench.Home.Ui.Sentence, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Only_my_browser_this_time_leaves_the_settings_alone()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.Coverage, CoverageMode.Computer));

        await PressAsync(bench, HomeAction.OnlyMyBrowser);
        Assert.IsType<Coverage.Browser>(bench.Connection.Request!.Coverage);
        Assert.Equal(CoverageMode.Computer, bench.Data.Settings.Current.Get(SettingsRegistry.Coverage));

        // Another setting must not bring the whole computer back in the middle of it.
        bench.Tell(Homes.Connected());
        bench.Home.Choices.Exit = "SE";
        bench.Settle();
        Assert.IsType<Coverage.Browser>(bench.Connection.Request!.Coverage);

        bench.Tell(Snapshots.Off);
        await bench.Home.PressCommand.ExecuteAsync(null);
        Assert.IsType<Coverage.WholeComputer>(bench.Connection.Request!.Coverage);
    }

    [AvaloniaFact]
    public async Task Whoever_chooses_what_uses_Tor_ends_only_my_browser_this_time()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.Coverage, CoverageMode.Computer).With(SettingsRegistry.Apps, Homes.Apps));
        await PressAsync(bench, HomeAction.OnlyMyBrowser);
        bench.Tell(Homes.Connected());
        var hint = bench.Window.GetVisualDescendants().OfType<PickField>().Single(field => field.Name == "ModeField");
        Assert.Contains("live", hint.Classes);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Coverage, CoverageMode.Apps));
        bench.Settle();

        Assert.IsType<Coverage.SomeApps>(bench.Connection.Request!.Coverage);
    }

    /// <summary>The list still marks the whole computer then, so taking that line changes no setting.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whoever_takes_the_whole_computer_again_gets_it_also_where_it_was_marked(bool withKeyboard)
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.Coverage, CoverageMode.Computer));
        await PressAsync(bench, HomeAction.OnlyMyBrowser);
        bench.Tell(Homes.Connected());
        bench.Connection.Calls.Clear();

        bench.Home.Choices.Open = HomeList.Mode;
        bench.Settle();
        var line = bench.Window.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.IsEffectivelyVisible && item.Content is Choice { Value: CoverageMode.Computer });
        Assert.True(line.IsSelected);
        if (withKeyboard) Stage.Press(bench.Window, PhysicalKey.Enter);
        else Stage.Click(bench.Window, line);
        bench.Settle();

        Assert.Equal(["apply"], bench.Connection.Calls);
        Assert.Equal(HomeList.None, bench.Home.Choices.Open);
        Assert.IsType<Coverage.WholeComputer>(bench.Connection.Request!.Coverage);
    }

    [AvaloniaFact]
    public async Task A_line_that_was_marked_all_the_time_changes_no_connection()
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.Coverage, CoverageMode.Computer));
        bench.Tell(Homes.Connected(new Coverage.WholeComputer([])));
        bench.Connection.Calls.Clear();

        bench.Home.Choices.TakeModeCommand.Execute(null);
        bench.Settle();

        Assert.Empty(bench.Connection.Calls);
    }

    /// <summary>Nobody asks before, so with a bridge chosen it never leads to a direct try, and own bridges never get company (#70).</summary>
    [AvaloniaTheory]
    [InlineData(BridgeUse.Meek, BridgeUse.Always)]
    [InlineData(BridgeUse.Never, BridgeUse.Automatic)]
    [InlineData(BridgeUse.Always, null)]
    [InlineData(BridgeUse.Automatic, null)]
    [InlineData(BridgeUse.Own, null)]
    public async Task Another_way_gives_up_a_narrow_choice_and_otherwise_opens_the_list(BridgeUse chosen, BridgeUse? wider)
    {
        await using var bench = await OpenAsync(Stage.Settings().With(SettingsRegistry.Bridges, chosen));

        await PressAsync(bench, HomeAction.OtherWay);

        Assert.Equal(wider ?? chosen, bench.Data.Settings.Current.Get(SettingsRegistry.Bridges));
        Assert.Equal((wider is not null, wider is null), (bench.Connection.Calls[^1] == "connect", bench.Home.Choices.IsWayOpen));
    }

    [AvaloniaTheory]
    [InlineData(nameof(HomeAction.AnyExit), null, null, "SE", "ABCDEF0123456789ABCDEF0123456789ABCDEF01")]
    [InlineData(nameof(HomeAction.AnyFirstRelay), "IS", "0123456789ABCDEF0123456789ABCDEF01234567", null, null)]
    public async Task A_relay_that_is_gone_is_given_up_and_the_other_choice_stays(string action, string? exitCountry, string? exitRelay, string? firstCountry, string? firstRelay)
    {
        await using var bench = await OpenAsync(Stage.Settings()
            .With(SettingsRegistry.ExitCountry, "IS").With(SettingsRegistry.ExitRelay, "0123456789ABCDEF0123456789ABCDEF01234567")
            .With(SettingsRegistry.EntryCountry, "SE").With(SettingsRegistry.EntryRelay, "ABCDEF0123456789ABCDEF0123456789ABCDEF01"));

        await PressAsync(bench, Enum.Parse<HomeAction>(action));

        var now = bench.Data.Settings.Current;
        Assert.Equal((exitCountry, exitRelay), (now.Get(SettingsRegistry.ExitCountry), now.Get(SettingsRegistry.ExitRelay)));
        Assert.Equal((firstCountry, firstRelay), (now.Get(SettingsRegistry.EntryCountry), now.Get(SettingsRegistry.EntryRelay)));
        Assert.Equal((exitRelay is not null, firstRelay is not null), (bench.Connection.Request!.Route.Exit is RelayPin.Relay, bench.Connection.Request.Route.First is RelayPin.Relay));
    }

    /// <summary>#85: a phone or a television needs the address of this computer, and nobody finds it by themselves.</summary>
    [AvaloniaFact]
    public async Task The_addresses_for_other_devices_stand_on_the_page_to_be_copied()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Connected() with { Ports = new LocalPorts(9050, 9080, [new IPEndPoint(IPAddress.Parse("192.0.2.7"), 9050)]) });

        var shared = Assert.Single(bench.Home.Ui.Shared);
        Assert.Equal("192.0.2.7:9050 for other devices", shared.Label);
        await bench.Home.CopyCommand.ExecuteAsync(shared.Value);
        Assert.Equal("192.0.2.7:9050", await bench.Window.Clipboard!.TryGetTextAsync());

        bench.Tell(Snapshots.Off);
        Assert.Empty(bench.Home.Ui.Shared);
    }

    [AvaloniaFact]
    public async Task A_new_user_gets_three_questions_and_then_the_page()
    {
        await using var bench = await OpenAsync(first: new FirstOpening(IsNew: true, Taken: null));
        var first = bench.Home.First!;
        Assert.Equal((true, false), (bench.Home.IsFirst, bench.Home.IsUsual));
        Assert.Equal(("en", "", CoverageMode.Browser), (first.Speaks, first.Place, first.Mode));

        (first.Speaks, first.Place, first.Mode) = ("de", "IR", CoverageMode.Computer);
        bench.Settle();
        var settings = bench.Data.Settings.Current;
        Assert.Equal(("de", "IR", CoverageMode.Computer), (settings.Get(SettingsRegistry.Language), settings.Get(SettingsRegistry.BridgeCountry), settings.Get(SettingsRegistry.Coverage)));
        Assert.Equal(("Verbinden", "Der ganze Computer"), (bench.Home.StartText, first.Modes[2].Text));

        first.Place = "";
        Assert.Null(bench.Data.Settings.Current.Get(SettingsRegistry.BridgeCountry));
        Assert.True(await bench.WillAskAgainAsync(), "Whoever closes the window here has not answered yet.");

        await bench.Home.PressCommand.ExecuteAsync(null);
        Assert.Equal("connect", bench.Connection.Calls[^1]);
        bench.Tell(Snapshots.Preparing);
        Assert.Equal((false, true), (bench.Home.IsFirst, bench.Home.IsUsual));
        Assert.False(await bench.WillAskAgainAsync());
    }

    /// <summary>
    /// Whoever wants the whole computer in Tor hears at once that the helper is missing, without any state in between. The
    /// questions have no room for the reason and for the buttons that help.
    /// </summary>
    [AvaloniaFact]
    public async Task A_first_try_that_fails_at_once_is_explained_and_not_hidden_behind_the_questions()
    {
        await using var bench = await OpenAsync(first: new FirstOpening(IsNew: true, Taken: null));
        bench.Home.First!.Mode = CoverageMode.Computer;
        bench.Connection.Refusal = new Reason(ReasonCode.HelperDidNotStart);

        await bench.Home.PressCommand.ExecuteAsync(null);
        bench.Settle();

        Assert.True(bench.Home.IsUsual);
        Assert.Equal("The admin helper did not start", bench.Home.Ui.Headline);
        Assert.False(await bench.WillAskAgainAsync());
    }

    [AvaloniaFact]
    public async Task A_new_user_can_look_around_first()
    {
        await using var bench = await OpenAsync(first: new FirstOpening(IsNew: true, Taken: null));

        bench.Home.LookAroundCommand.Execute(null);

        Assert.True(bench.Home.IsUsual);
        Assert.Equal(["clean up"], bench.Connection.Calls);
        Assert.False(await bench.WillAskAgainAsync());
    }

    [AvaloniaTheory]
    [InlineData(null, true)]
    [InlineData("bridges.json", false)]
    public async Task Nobody_counts_as_new_only_because_the_files_cannot_be_read(string? heldFile, bool isNew)
    {
        await using var bench = await AppBench.OpenAsync(heldFile: heldFile);

        Assert.Equal(isNew, FirstOpening.Of(bench.Data, taken: null).IsNew);
    }

    [AvaloniaFact]
    public async Task Somebody_who_comes_from_3x_reads_what_was_taken_and_is_asked_nothing()
    {
        await using var bench = await OpenAsync(first: new FirstOpening(IsNew: false, Homes.Report));
        Assert.Equal((false, false), (bench.Home.IsFirst, bench.Home.IsUsual));
        Assert.StartsWith("Your settings and bridges from OnionHop 3 are taken over. 12 bridges", bench.Home.Sheet!.Text, StringComparison.Ordinal);

        await bench.Home.DoCommand.ExecuteAsync(Assert.Single(bench.Home.Sheet!.Buttons));

        Assert.True(bench.Home.IsUsual);
        Assert.Equal(["clean up"], bench.Connection.Calls);
    }

    [Fact]
    public void Damaged_files_of_3x_are_not_called_taken_over()
    {
        var report = Homes.Report with { NewBridges = 0, UnusableBridges = 0, DamagedFiles = ["settings.json"] };

        Assert.Equal("OnionHop took over what it could read. These files of OnionHop 3 are damaged: settings.json", HomeSheet.Import(report, English()).Text);
        Assert.StartsWith("Your settings and bridges from OnionHop 3 are taken over.", HomeSheet.Import(Homes.Report, English()).Text, StringComparison.Ordinal);

        static Texts English() => Texts.Of(Language.All.First(known => known.Code == "en"));
    }

    /// <summary>Some desktops of Linux have no proxy setting. There a browser has to be told by hand, and OnionHop says how.</summary>
    [AvaloniaFact]
    public async Task Without_a_system_proxy_the_page_says_what_to_type_in()
    {
        await using var bench = await AppBench.OpenAsync(first: new FirstOpening(IsNew: true, Taken: null));
        bench.Connection.HasSystemProxy = false;
        await bench.App.OpenAsync(isInTray: false);
        bench.Settle();
        Assert.Equal("This desktop has no system proxy. OnionHop shows you what to type in.", bench.Home.First!.Modes[0].Hint);

        bench.Tell(Homes.Connected() with { SystemProxyOn = false });
        Assert.Contains("127.0.0.1:9050", bench.Home.Ui.Sentence, StringComparison.Ordinal);
        Assert.Equal((false, false), (bench.Home.Ui.Protection.CanChange, bench.Home.IsProtected));
        await PressAsync(bench, HomeAction.HelpWithBrowser);
        Assert.Equal(["127.0.0.1:9050", "127.0.0.1:9080"], bench.Home.Sheet!.Values.Select(line => line.Value));

        // The connection stands, so there is nothing to try again.
        Assert.Equal("Close", Assert.Single(bench.Home.Sheet.Buttons).Text);
        await bench.Home.DoCommand.ExecuteAsync(Assert.Single(bench.Home.Sheet!.Buttons));
        Assert.DoesNotContain("connect", bench.Connection.Calls);
    }

    [AvaloniaFact]
    public async Task A_sheet_changes_its_language_too_and_leads_to_another_try()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Homes.Failed(ReasonCode.EngineMissing));
        await PressAsync(bench, HomeAction.HelpWithScanner);

        bench.Data.Settings.Update(settings => settings.With(SettingsRegistry.Language, "de"));
        bench.Settle();
        Assert.Equal("Wenn ein Virenscanner Tor stoppt", bench.Home.Sheet!.Title);

        await bench.Home.DoCommand.ExecuteAsync(Assert.Single(bench.Home.Sheet!.Buttons));
        Assert.Equal((null, "connect"), (bench.Home.Sheet, bench.Connection.Calls[^1]));
    }

    private static async Task PressAsync(AppBench bench, HomeAction action) => await bench.Home.DoCommand.ExecuteAsync(new HomeButton(action, "word"));

    private static async Task<AppBench> OpenAsync(AppSettings? settings = null, FirstOpening? first = null)
    {
        var bench = await AppBench.OpenAsync(settings, first: first);
        await bench.App.OpenAsync(isInTray: false);
        bench.Settle();
        return bench;
    }
}
