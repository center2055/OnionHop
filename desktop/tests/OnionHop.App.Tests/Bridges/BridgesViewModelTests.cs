using Avalonia.Headless.XUnit;
using OnionHop.App.Bridges;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Bridges;

public sealed class BridgesViewModelTests
{
    private static readonly string New = BridgeSamples.Obfs4("198.51.100.61:443", 6);

    /// <summary>#70: pasting must not take away what somebody already has.</summary>
    [AvaloniaFact]
    public async Task Pasted_bridges_come_into_the_list_and_none_goes()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.AddCommand.Execute(null);
        var box = (PasteBox)bench.Bridges.Sheet!;

        box.Text = $"Hello, here they are:\n{New}\nobfs4 192.0.2.77 cut off\n{BridgeSamples.Five.All[0].Text}";
        Assert.Equal("2 bridges found. One of them is in your list already.", box.Found);
        box.AddCommand.Execute(null);

        Assert.Equal([.. BridgeSamples.Five.All.Select(bridge => bridge.Text), New], Own(bench).All.Select(bridge => bridge.Text));
        Assert.Equal((BridgeSamples.Five.All[0], "Hello, here they are:\nobfs4 192.0.2.77 cut off"), (Own(bench).All[0], box.Text));
        Assert.Same(box, bench.Bridges.Sheet);
    }

    [AvaloniaFact]
    public async Task When_every_line_was_good_the_box_closes_and_the_new_bridges_are_chosen()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.AddCommand.Execute(null);
        var box = (PasteBox)bench.Bridges.Sheet!;

        box.Text = New;
        box.AddCommand.Execute(null);

        Assert.True(bench.Bridges.IsUsual);
        Assert.Equal([New], bench.Bridges.Chosen.SelectedItems.Select(row => row!.Bridge.Text));
    }

    /// <summary>People asked to name two or three bridges and to use only those.</summary>
    [AvaloniaFact]
    public async Task Only_the_chosen_ones_are_used_and_that_can_be_taken_back()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(0);
        bench.Bridges.Chosen.Select(2);
        await PressAsync(bench, BridgesAction.UseOnlyChosen);

        Assert.Equal([true, false, true, false, false], Own(bench).All.Select(bridge => bridge.IsOn));
        Assert.Equal((BridgeUse.Own, "Only 2 bridges are used now."), (Way(bench), bench.Bridges.Ui.Foot.Text));
        Assert.Contains("From the list below", bench.Bridges.Ui.Way.Hint, StringComparison.Ordinal);

        await PressAsync(bench, BridgesAction.Undo);
        Assert.Equal((BridgeSamples.Five, BridgeUse.Automatic), (Own(bench), Way(bench)));
    }

    /// <summary>Whoever has chosen another way since then keeps it.</summary>
    [AvaloniaFact]
    public async Task Taking_it_back_leaves_a_way_that_was_chosen_since_then()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(0);
        await PressAsync(bench, BridgesAction.UseOnlyChosen);
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Bridges, BridgeUse.Never));

        await PressAsync(bench, BridgesAction.Undo);

        Assert.Equal(BridgeUse.Never, Way(bench));
    }

    [AvaloniaFact]
    public async Task A_deleted_bridge_comes_back_to_its_place_and_what_came_since_then_stays()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(1);
        await PressAsync(bench, BridgesAction.Delete);
        Assert.Equal((4, "Bridge deleted"), (Own(bench).All.Length, bench.Bridges.Ui.Foot.Text));
        bench.Data.Bridges.Update(own => own.Add(OwnBridges.Read(New)));
        bench.Settle();

        await PressAsync(bench, BridgesAction.Undo);

        Assert.Equal([.. BridgeSamples.Five.All, new OwnBridge(New)], Own(bench).All);
    }

    [AvaloniaFact]
    public async Task A_changed_bridge_keeps_its_place_and_loses_a_test_that_was_about_another_line()
    {
        await using var bench = await OpenAsync();
        bench.Data.Bridges.Update(own => own.Change(own.All[0].Identity, bridge => bridge with { IsOn = false }));
        bench.Settle();
        bench.Bridges.Chosen.Select(0);
        await PressAsync(bench, BridgesAction.Change);
        var box = (ChangeBox)bench.Bridges.Sheet!;

        box.Line = BridgeSamples.Five.All[1].Text;
        Assert.Equal((false, "This bridge is in your list already."), (box.CanSave, box.Problem));
        (box.Line, box.Name) = (New, " Jane ");
        box.SaveCommand.Execute(null);

        Assert.Equal((new OwnBridge(New, IsOn: false, Name: "Jane"), true, 5), (Own(bench).All[0], bench.Bridges.IsUsual, Own(bench).All.Length));
        await PressAsync(bench, BridgesAction.Undo);
        Assert.Equal(BridgeSamples.Five.All[0] with { IsOn = false }, Own(bench).All[0]);
    }

    [AvaloniaFact]
    public async Task A_bridge_can_rest_for_a_while()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(0);

        await PressAsync(bench, BridgesAction.SwitchOff);
        Assert.Equal((false, "switched off"), (Own(bench).All[0].IsOn, bench.Bridges.Rows[0].Ui.Aside));

        await PressAsync(bench, BridgesAction.SwitchOn);
        Assert.Equal((BridgeSamples.Five, ""), (Own(bench), bench.Bridges.Rows[0].Ui.Aside));
    }

    /// <summary>#56: every line has a button of its own, and it takes this line and no other.</summary>
    [AvaloniaFact]
    public async Task Each_line_can_be_copied_and_says_so_for_a_moment()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(0);

        await bench.Bridges.CopyRowCommand.ExecuteAsync(bench.Bridges.Rows[1]);

        Assert.Equal(BridgeSamples.Five.All[1].Text, await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(bench.Window.Clipboard!));
        Assert.Equal([false, true, false, false, false], bench.Bridges.Rows.Select(row => row.Ui.IsCopied));
        bench.Time.Advance(BridgesViewModel.Moment);
        bench.Settle();
        Assert.DoesNotContain(bench.Bridges.Rows, row => row.Ui.IsCopied);
    }

    /// <summary>Whoever reads "Copied" goes away and pastes something else to a friend.</summary>
    [AvaloniaFact]
    public async Task Nothing_says_copied_while_another_program_holds_the_clipboard()
    {
        await using var bench = await OpenAsync();
        bench.IsClipboardHeld = true;

        await bench.Bridges.CopyRowCommand.ExecuteAsync(bench.Bridges.Rows[1]);

        Assert.DoesNotContain(bench.Bridges.Rows, row => row.Ui.IsCopied);
        Assert.Contains("Another program holds the clipboard: Timeout opening clipboard.", bench.Log);
    }

    /// <summary>#56, #69: somebody looks for the bridge that works in order to give it to a friend.</summary>
    [AvaloniaFact]
    public async Task The_bridge_in_use_stands_on_top()
    {
        await using var bench = await OpenAsync();

        bench.Tell(BridgeSamples.Through(BridgeSamples.Five.All[4].Text));

        Assert.Equal((BridgeSamples.Five.All[4], true, "in use"), (bench.Bridges.Rows[0].Bridge, bench.Bridges.Rows[0].Ui.IsInUse, bench.Bridges.Rows[0].Ui.Tested));
        Assert.Single(bench.Bridges.Rows, row => row.Ui.IsInUse);
    }

    [AvaloniaTheory]
    [InlineData("connecting")]
    [InlineData("without a bridge")]
    public async Task No_bridge_is_in_use_while_the_connection_does_not_go_through_one(string state)
    {
        await using var bench = await OpenAsync();
        var through = BridgeSamples.Through(BridgeSamples.Five.All[0].Text);

        bench.Tell(state == "connecting" ? through with { State = Snapshots.Connecting.State } : Home.Homes.Connected(isDirect: true));

        Assert.DoesNotContain(bench.Bridges.Rows, row => row.Ui.IsInUse);
    }

    /// <summary>#70 and 3.7.6: a bridge out of a file keeps its own kind, and what is there stays.</summary>
    [AvaloniaFact]
    public async Task A_file_is_added_and_what_cannot_be_used_stays_to_be_mended()
    {
        await using var bench = await OpenAsync();
        bench.Files.Text = $"# {BridgeSamples.WebTunnel("spare.example.org", 8)}\nobfs4 192.0.2.77\n";

        await bench.Bridges.ImportCommand.ExecuteAsync(null);

        Assert.Equal((6, false, Transport.WebTunnel), (Own(bench).All.Length, Own(bench).All[5].IsOn, Own(bench).All[5].Line!.Transport));
        Assert.Equal("obfs4 192.0.2.77", ((PasteBox)bench.Bridges.Sheet!).Text);
    }

    [AvaloniaFact]
    public async Task A_file_without_a_bridge_or_one_that_cannot_be_read_changes_nothing_and_says_so()
    {
        await using var bench = await OpenAsync();
        bench.Files.Text = "A letter to a friend";
        await bench.Bridges.ImportCommand.ExecuteAsync(null);
        Assert.Equal(("There is no bridge in this file.", null), (bench.Bridges.Ui.Foot.Text, bench.Bridges.Sheet));

        bench.Files.IsBroken = true;
        await bench.Bridges.ImportCommand.ExecuteAsync(null);
        Assert.Equal("The file could not be read.", bench.Bridges.Ui.Foot.Text);
        await bench.Bridges.ExportCommand.ExecuteAsync(null);
        Assert.Equal(("The file could not be written.", BridgeSamples.Five), (bench.Bridges.Ui.Foot.Text, Own(bench)));
    }

    [AvaloniaFact]
    public async Task What_was_exported_can_be_imported_with_the_same_ones_switched_off()
    {
        await using var bench = await OpenAsync();
        bench.Data.Bridges.Update(own => own.Change(own.All[2].Identity, bridge => bridge with { IsOn = false }));
        bench.Settle();

        await bench.Bridges.ExportCommand.ExecuteAsync(null);

        Assert.Equal(Own(bench).All.Select(bridge => (bridge.Text, bridge.IsOn)), OwnBridges.Read(bench.Files.Written!).Select(bridge => (bridge.Text, bridge.IsOn)));
    }

    /// <summary>3.9, 3.11: the name of a server can already be too much for somebody who hides Tor from the provider.</summary>
    [AvaloniaFact]
    public async Task Without_Tor_nothing_goes_out_before_the_page_has_said_what_the_provider_sees()
    {
        await using var bench = await OpenAsync();
        await bench.Bridges.AskCommand.ExecuteAsync(null);
        Assert.Contains("provider", Sheet(bench).Text, StringComparison.Ordinal);
        await bench.Bridges.LoadCommand.ExecuteAsync(null);
        Assert.Contains("provider", Sheet(bench).Text, StringComparison.Ordinal);
        Assert.Empty(bench.Connection.Calls);

        await PressAsync(bench, BridgesAction.LoadLists);
        Assert.Equal("load lists for DE", bench.Connection.Calls[0]);
    }

    [AvaloniaFact]
    public async Task Through_Tor_it_asks_at_once_and_for_the_country_that_a_connect_takes()
    {
        await using var bench = await OpenAsync(settings => settings.With(SettingsRegistry.BridgeCountry, "TM"));
        bench.Tell(Home.Homes.Connected());

        await bench.Bridges.AskCommand.ExecuteAsync(null);

        Assert.Equal(["ask Tor for TM"], bench.Connection.Calls);
    }

    [AvaloniaTheory]
    [InlineData("new", "Tor has bridges for you", "Chosen for your country: Germany.", "Add,Set the clock")]
    [InlineData("known", "Ask Tor for bridges", "Nothing new. All bridges that Tor has sent are in your list already.", "Close,Set the clock")]
    [InlineData("none", "Ask Tor for bridges", "", "Load bridges")]
    [InlineData("nothing", "Ask Tor for bridges", "", "Ask Tor for bridges,Load bridges")]
    [InlineData("clock", "Ask Tor for bridges", "", "Ask Tor for bridges")]
    public async Task Every_answer_of_Tor_is_said_in_words_and_with_what_helps(string answer, string title, string text, string buttons)
    {
        await using var bench = await OpenAsync();
        bench.Tell(Home.Homes.Connected());
        bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(answer switch
        {
            "new" => new TorsAnswer.Bridges([BridgeSamples.Line(New), BridgeSamples.Five.All[0].Line!], IsClockWrong: true),
            "known" => new TorsAnswer.Bridges([BridgeSamples.Five.All[0].Line!], IsClockWrong: true),
            "none" => new TorsAnswer.Bridges([], IsClockWrong: false),
            "clock" => new TorsAnswer.NoAnswer(new Reason(ReasonCode.ClockWrong)),
            _ => new TorsAnswer.NoAnswer(null),
        });

        await bench.Bridges.AskCommand.ExecuteAsync(null);

        var sheet = Sheet(bench);
        Assert.Equal((title, buttons), (sheet.Title, string.Join(',', sheet.Buttons.Select(button => button.Text))));
        Assert.StartsWith(text, sheet.Text, StringComparison.Ordinal);
        Assert.NotEqual("", sheet.Text);
        Assert.Equal(answer == "new" ? ["198.51.100.61:443"] : [], sheet.Bridges.Select(bridge => bridge.Address));
        Assert.Equal(answer is "new" or "known", sheet.Warning.Contains("clock", StringComparison.Ordinal));
        Assert.Equal(BridgeSamples.Five, Own(bench));
    }

    [AvaloniaFact]
    public async Task Bridges_from_Tor_are_only_added_after_a_click()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Home.Homes.Connected());
        bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(new TorsAnswer.Bridges([BridgeSamples.Line(New)], IsClockWrong: false));
        await bench.Bridges.AskCommand.ExecuteAsync(null);
        Assert.Equal(5, Own(bench).All.Length);

        await PressAsync(bench, BridgesAction.AddFromTor);

        Assert.Equal((6, New, true), (Own(bench).All.Length, Own(bench).All[^1].Text, bench.Bridges.IsUsual));
    }

    [AvaloniaFact]
    public async Task While_a_connection_is_made_the_page_says_to_try_again_later()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Snapshots.Connecting);
        bench.Connection.OnAskTor = _ => Task.FromResult<TorsAnswer?>(null);

        await bench.Bridges.AskCommand.ExecuteAsync(null);

        Assert.Equal((null, "OnionHop is connecting right now. Try it again afterwards."), (bench.Bridges.Sheet, bench.Bridges.Ui.Foot.Text));
    }

    /// <summary>#57: a new list must not change what somebody has chosen.</summary>
    [AvaloniaTheory]
    [InlineData(LoadResult.Loaded)]
    [InlineData(LoadResult.UpToDate)]
    [InlineData(LoadResult.Failed)]
    public async Task Loaded_bridges_are_shown_and_neither_the_list_of_the_user_nor_the_choice_changes(LoadResult result)
    {
        await using var bench = await OpenAsync(settings => settings.With(SettingsRegistry.Bridges, BridgeUse.WebTunnel));
        bench.Tell(Home.Homes.Connected());
        bench.Connection.Public = [BridgeSamples.Line(New), BridgeSamples.Line(BridgeSamples.Plain("203.0.113.9:443", 9))];
        bench.Connection.Lists = result;

        await bench.Bridges.LoadCommand.ExecuteAsync(null);

        Assert.Equal(("Public bridges", true), (bench.Bridges.Ui.Title, bench.Bridges.IsUsual));
        Assert.EndsWith("Start a scan to find the ones that answer.", bench.Bridges.Ui.Foot.Text, StringComparison.Ordinal);
        Assert.Equal((BridgeSamples.Five, BridgeUse.WebTunnel), (Own(bench), Way(bench)));

        // A plain bridge shows the provider that somebody uses Tor.
        Assert.Equal([New], bench.Bridges.Rows.Select(row => row.Bridge.Text));
        bench.Bridges.Type = Transport.Plain;
        Assert.Equal(["203.0.113.9:443"], bench.Bridges.Rows.Select(row => row.Ui.Address));
    }

    [AvaloniaFact]
    public async Task Every_text_of_the_page_changes_with_the_language()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(1);
        await PressAsync(bench, BridgesAction.Delete);
        await bench.Bridges.AskCommand.ExecuteAsync(null);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Language, "de"));
        bench.Settle();

        Assert.Equal(("Brücke gelöscht", "Tor nach Brücken fragen", "heute", "Alle Typen"), (bench.Bridges.Ui.Foot.Text, Sheet(bench).Title, bench.Bridges.Rows[0].Ui.Tested, bench.Bridges.Types[0].Text));
    }

    [AvaloniaFact]
    public async Task Only_whoever_uses_the_own_list_gets_a_new_connection_after_a_change_of_it()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Home.Homes.Connected());
        bench.Data.Bridges.Update(own => own.Add(OwnBridges.Read(New)));
        bench.Settle();
        Assert.Empty(bench.Connection.Calls);
        Assert.Equal("", bench.Bridges.Ui.Reconnects);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Bridges, BridgeUse.Own));
        bench.Settle();
        bench.Connection.Calls.Clear();
        bench.Data.Bridges.Update(own => own.Remove(own.All[0].Identity));
        bench.Settle();

        Assert.Equal(["apply"], bench.Connection.Calls);
        Assert.Equal(5, bench.Connection.Request!.Bridges.Own.Length);
    }

    /// <summary>With another way in use only one button here reaches the connection, and it says so while it can be pressed.</summary>
    [AvaloniaFact]
    public async Task The_button_that_makes_Home_use_the_list_says_that_it_reconnects_Tor()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(1);
        Assert.Equal("", bench.Bridges.Ui.Reconnects);

        bench.Tell(Home.Homes.Connected());
        Assert.Equal("“Use only this one” reconnects Tor for a moment.", bench.Bridges.Ui.Reconnects);
        bench.Bridges.Chosen.Clear();
        Assert.Equal("", bench.Bridges.Ui.Reconnects);

        bench.Bridges.Chosen.Select(1);
        await PressAsync(bench, BridgesAction.UseOnlyChosen);
        Assert.Equal(BridgePolicy.Own, bench.Connection.Request!.Bridges.Policy);

        // It gives Home its old way back, which is another start of Tor too.
        Assert.Equal("“Undo” reconnects Tor for a moment.", bench.Bridges.Ui.Reconnects);
        await PressAsync(bench, BridgesAction.Undo);
        Assert.Equal((BridgePolicy.Automatic, ""), (bench.Connection.Request!.Bridges.Policy, bench.Bridges.Ui.Reconnects));
    }

    /// <summary>What it says is what a change then does, see StandingWishesTests.</summary>
    [AvaloniaFact]
    public async Task What_a_change_of_the_own_list_does_depends_on_the_connection()
    {
        await using var bench = await OpenAsync(now => now.With(SettingsRegistry.Bridges, BridgeUse.Own));
        Assert.Equal("", bench.Bridges.Ui.Reconnects);

        bench.Tell(Home.Homes.In(new ConnectionState.Reconnecting(new Reason(ReasonCode.EngineStopped), Now: null, NextTry: null)));
        Assert.Equal("Tor is not connected right now. A change to your bridges counts at once, and Tor starts from the beginning.", bench.Bridges.Ui.Reconnects);

        // Nobody knows which one is in use, so it can be any.
        bench.Tell(Home.Homes.Connected());
        Assert.Equal("New bridges count from the next connect. Deleting, changing or switching off one reconnects Tor.", bench.Bridges.Ui.Reconnects);

        bench.Tell(BridgeSamples.Through(BridgeSamples.Five.All[0].Text));
        Assert.Equal("New bridges count from the next connect. Deleting, changing or switching off the one in use reconnects Tor.", bench.Bridges.Ui.Reconnects);
    }

    /// <summary>With the own list only somebody who chooses another one leaves the bridge in use. With another way everybody does.</summary>
    [AvaloniaFact]
    public async Task The_button_says_that_it_reconnects_only_if_it_does()
    {
        await using var bench = await OpenAsync();
        bench.Tell(BridgeSamples.Through(BridgeSamples.Five.All[0].Text));
        bench.Bridges.Chosen.Select(0);
        Assert.Equal("“Use only this one” reconnects Tor for a moment.", bench.Bridges.Ui.Reconnects);

        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Bridges, BridgeUse.Own));
        bench.Settle();
        Assert.StartsWith("New bridges count from the next connect.", bench.Bridges.Ui.Reconnects, StringComparison.Ordinal);

        bench.Bridges.Chosen.Clear();
        bench.Bridges.Chosen.Select(1);
        Assert.Equal("“Use only this one” reconnects Tor for a moment.", bench.Bridges.Ui.Reconnects);
    }

    [AvaloniaTheory]
    [InlineData(true, "New bridges count from the next connect. Deleting, changing or switching off the one in use reconnects Tor.")]
    [InlineData(false, "“Undo” reconnects Tor for a moment.")]
    public async Task Undo_says_that_it_reconnects_if_it_takes_the_bridge_in_use_away(bool wasOnBefore, string words)
    {
        await using var bench = await OpenAsync(now => now.With(SettingsRegistry.Bridges, BridgeUse.Own));
        var (first, second) = (BridgeSamples.Five.All[0], BridgeSamples.Five.All[2]);
        if (!wasOnBefore) bench.Data.Bridges.Update(own => own.Only(new[] { first }.Identities()));
        bench.Home.PressCommand.Execute(null);
        bench.Tell(BridgeSamples.Through(first.Text));
        bench.Bridges.Chosen.Select(1);
        await PressAsync(bench, BridgesAction.UseOnlyChosen);
        bench.Tell(BridgeSamples.Through(second.Text));

        Assert.Equal(words, bench.Bridges.Ui.Reconnects);
        await PressAsync(bench, BridgesAction.Undo);
        Assert.Equal(wasOnBefore, bench.Connection.Request!.Bridges.Own.Contains(second.Line!));
    }

    /// <summary>#71: a front that is switched off is not used, so it does not count.</summary>
    [AvaloniaFact]
    public async Task Only_front_addresses_in_use_are_counted()
    {
        await using var bench = await OpenAsync(settings => settings.With(SettingsRegistry.Fronts, [new OwnFront("one.example", IsOn: true), new OwnFront("two.example", IsOn: false)]));

        Assert.Equal("1", bench.Bridges.Ui.Fronts);
    }

    private static OwnBridges Own(AppBench bench) => bench.Data.Bridges.Current;

    private static BridgeUse Way(AppBench bench) => bench.Data.Settings.Current.Get(SettingsRegistry.Bridges);

    private static TorSheet Sheet(AppBench bench) => (TorSheet)bench.Bridges.Sheet!;

    private static async Task PressAsync(AppBench bench, BridgesAction action)
    {
        var buttons = bench.Bridges.Sheet is TorSheet sheet ? sheet.Buttons : bench.Bridges.Ui.Foot.Buttons;
        await bench.Bridges.DoCommand.ExecuteAsync(buttons.Single(button => button.Action == action));
        bench.Settle();
    }

    private static async Task<AppBench> OpenAsync(Func<AppSettings, AppSettings>? change = null)
    {
        var bench = await AppBench.OpenAsync(change?.Invoke(Stage.Settings()) ?? Stage.Settings());
        bench.Data.Bridges.Update(_ => BridgeSamples.Five);
        bench.Show();
        return bench;
    }
}
