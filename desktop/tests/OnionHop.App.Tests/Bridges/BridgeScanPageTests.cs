using Avalonia.Headless.XUnit;
using OnionHop.App.Bridges;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Bridges;

/// <summary>The scan as somebody sees it who sits before the page.</summary>
public sealed class BridgeScanPageTests
{
    [AvaloniaFact]
    public async Task Each_answer_is_seen_at_once_and_no_line_moves_before_the_end()
    {
        await using var bench = await OpenAsync();
        var before = Addresses(bench);
        bench.Bridges.ScanCommand.Execute(null);

        // First the one that was never tested, then the oldest results.
        Assert.Equal(["198.51.100.7:8443", "example.net", "192.0.2.11:443", "192.0.2.12:9001", "files.example.com"], bench.Connection.Scan!.Asked.Select(BridgeAddress.Of));
        Assert.Equal(TimeSpan.FromSeconds(10), bench.Connection.Scan.Limits.TimeForOne);
        Answer(bench, scan => scan.Works(0, 30));
        Answer(bench, scan => scan.IsSilent(2));

        Assert.Equal((true, "Tested: 2 of 5. Answers: 1."), (bench.Bridges.Ui.IsScanning, bench.Bridges.Ui.ScanLine));
        Assert.Equal(["no answer", "testing", "testing", "testing", "30 ms"], bench.Bridges.Rows.Select(row => Plain(row.Ui.Ping)));
        Assert.Equal((before, BridgeSamples.Five), (Addresses(bench), bench.Data.Bridges.Current));

        Answer(bench, scan => scan.End());
        Assert.Equal(("198.51.100.7:8443", false), (Addresses(bench).Split(' ')[0], bench.Bridges.Ui.IsScanning));
    }

    /// <summary>#98: short lists were cut down to what answered.</summary>
    [AvaloniaFact]
    public async Task After_a_scan_only_the_ones_that_answer_can_be_used_and_the_others_stay_in_the_list()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.ScanCommand.Execute(null);
        Answer(bench, scan => scan.Works(0, 30));
        Answer(bench, scan => scan.Works(1, 70));
        Answer(bench, scan => scan.IsSilent(2));
        Answer(bench, scan => scan.End());
        Assert.Equal(BridgeUse.Automatic, bench.Data.Settings.Current.Get(SettingsRegistry.Bridges));

        Press(bench, BridgesAction.UseOnlyAnswering);

        // The two that the scan did not come to are not used either, although they answered on another day.
        Assert.Equal([false, false, false, true, true], bench.Data.Bridges.Current.All.Select(bridge => bridge.IsOn));
        Assert.Equal(BridgeUse.Own, bench.Data.Settings.Current.Get(SettingsRegistry.Bridges));
        Assert.True(bench.Data.Bridges.Current.All[0].Test!.Worked == false && bench.Data.Bridges.Current.All[4].Test!.Milliseconds == 30);
    }

    /// <summary>#74: a network that blocks the test made whole lists look dead.</summary>
    [AvaloniaFact]
    public async Task A_scan_without_an_answer_says_that_the_network_may_be_the_reason()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.ScanCommand.Execute(null);
        foreach (var place in Enumerable.Range(0, 5)) Answer(bench, scan => scan.IsSilent(place));
        Answer(bench, scan => scan.End());

        Assert.Contains("Maybe this network blocks the test", bench.Bridges.Ui.Foot.Text, StringComparison.Ordinal);
        Assert.Empty(bench.Bridges.Ui.Foot.Buttons);
    }

    [AvaloniaFact]
    public async Task Without_a_network_nothing_is_stored_and_the_page_says_why()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.ScanCommand.Execute(null);
        Answer(bench, scan => scan.IsSilent(0));
        Answer(bench, scan => scan.End(new Reason(ReasonCode.NoNetwork)));

        Assert.Equal(BridgeSamples.Five, bench.Data.Bridges.Current);
        Assert.Equal(("No network", "Check Wi-Fi or the cable."), (bench.Bridges.Ui.ScanLine, bench.Bridges.Ui.Foot.Text));
    }

    /// <summary>The tunnel lets OnionHop itself out, so the answers come from this network also then.</summary>
    [AvaloniaFact]
    public async Task While_the_whole_computer_uses_Tor_bridges_are_tested_as_always()
    {
        await using var bench = await OpenAsync();
        bench.Tell(Home.Homes.Connected(new Coverage.WholeComputer([])));
        bench.Bridges.Chosen.Select(1);

        Press(bench, BridgesAction.Test);

        Assert.Contains("test", bench.Connection.Calls);
        Assert.True(bench.Bridges.Ui.IsScanning);
    }

    /// <summary>#74: a silence says nothing after a stop, when nobody has looked whether anything of this kind answers here.</summary>
    [AvaloniaFact]
    public async Task A_stopped_scan_keeps_what_it_knows_for_certain()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.ScanCommand.Execute(null);
        Answer(bench, scan => scan.Works(0, 30));
        Answer(bench, scan => scan.IsSilent(1));
        Answer(bench, scan => scan.IsSilent(2));

        bench.Bridges.ScanCommand.Execute(null);
        bench.Settle();

        var own = bench.Data.Bridges.Current.All;
        Assert.False(bench.Bridges.Ui.IsScanning);
        Assert.Equal((30, false), (own[4].Test!.Milliseconds, own[0].Test!.Worked));
        Assert.Equal(BridgeSamples.Five.All[3], own[3]);
    }

    /// <summary>The page hears of it, so that nobody waits for it, but it is no result.</summary>
    [AvaloniaFact]
    public async Task A_stopped_scan_takes_no_result_from_a_bridge_that_it_could_not_ask()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.ScanCommand.Execute(null);
        Answer(bench, scan => scan.Works(0, 30));
        Answer(bench, scan => scan.IsLeftOut(2));
        Assert.Equal("Tested: 1 of 5. Answers: 1.", bench.Bridges.Ui.ScanLine);

        bench.Bridges.ScanCommand.Execute(null);
        bench.Settle();

        Assert.Equal((BridgeSamples.Five.All[0], 30), (bench.Data.Bridges.Current.All[0], bench.Data.Bridges.Current.All[4].Test!.Milliseconds));
    }

    /// <summary>"Use only these" means the ones that have answered this scan, and not those that did on another day.</summary>
    [AvaloniaTheory]
    [InlineData(true, "New bridges count from the next connect. Deleting, changing or switching off the one in use reconnects Tor.")]
    [InlineData(false, "“Use only these” reconnects Tor for a moment.")]
    public async Task The_button_after_a_scan_says_that_it_reconnects_if_the_bridge_in_use_gave_no_answer(bool hasAnswered, string words)
    {
        await using var bench = await OpenAsync();
        bench.Data.Settings.Update(now => now.With(SettingsRegistry.Bridges, BridgeUse.Own));
        bench.Home.PressCommand.Execute(null);
        bench.Tell(BridgeSamples.Through(BridgeSamples.Five.All[0].Text));
        bench.Bridges.ScanCommand.Execute(null);
        Answer(bench, scan => scan.Works(0, 30));
        if (hasAnswered) Answer(bench, scan => scan.Works(2, 40));
        Answer(bench, scan => scan.End());

        Assert.Equal(words, bench.Bridges.Ui.Reconnects);
        Press(bench, BridgesAction.UseOnlyAnswering);
        Assert.Equal(hasAnswered, bench.Connection.Request!.Bridges.Own.Contains(BridgeSamples.Five.All[0].Line!));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task While_somebody_reads_the_list_its_order_waits(bool isChosen)
    {
        await using var bench = await OpenAsync();
        var before = Addresses(bench);
        bench.Bridges.ScanCommand.Execute(null);
        if (isChosen) bench.Bridges.Chosen.Select(1);
        else bench.Bridges.IsScrolled = true;
        Answer(bench, scan => scan.Works(0, 30));
        Answer(bench, scan => scan.End());
        Assert.Equal(before, Addresses(bench));

        if (isChosen) bench.Bridges.LetGoCommand.Execute(null);
        else bench.Bridges.IsScrolled = false;

        Assert.StartsWith("198.51.100.7:8443", Addresses(bench), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task An_empty_list_leads_to_a_scan_of_public_bridges_and_none_of_them_is_saved_without_a_click()
    {
        await using var bench = await OpenPublicAsync();
        Assert.Equal((true, TestLimits.Search), (bench.Bridges.Ui.IsPublic, bench.Connection.Scan!.Limits));
        Answer(bench, scan => scan.IsSilent(0));
        Answer(bench, scan => scan.Works(1, 60));
        Answer(bench, scan => scan.Works(2, 40));
        Answer(bench, scan => scan.End());
        var found = bench.Connection.Scan.Asked;

        // The results stay when somebody looks at the own list in between.
        bench.Bridges.ShowOwnCommand.Execute(null);
        Assert.Empty(bench.Bridges.Rows);
        bench.Bridges.ScanCommand.Execute(null);
        bench.Bridges.ScanCommand.Execute(null);
        bench.Settle();
        Assert.Equal([found[2], found[1]], bench.Bridges.Rows.Take(2).Select(row => row.Bridge.Line!));
        Assert.Empty(bench.Data.Bridges.Current.All);

        bench.Bridges.Chosen.Select(0);
        Press(bench, BridgesAction.AddChosen);
        Assert.Equal([(found[2].Raw, 40)], bench.Data.Bridges.Current.All.Select(bridge => (bridge.Text, bridge.Test!.Milliseconds!.Value)));
        Assert.False(bench.Bridges.Ui.IsPublic);
    }

    /// <summary>The key for it works in every list. In the public one the same line can stand that somebody has at home.</summary>
    [AvaloniaFact]
    public async Task Among_public_bridges_nothing_of_the_own_ones_can_be_deleted()
    {
        await using var bench = await OpenPublicAsync();
        Answer(bench, scan => scan.Works(0, 60));
        Answer(bench, scan => scan.End());
        bench.Data.Bridges.Update(own => own.Add([bench.Bridges.Rows[0].Bridge]));
        bench.Settle();
        bench.Bridges.Chosen.Select(0);

        bench.Bridges.DeleteChosenCommand.Execute(null);

        Assert.True(bench.Bridges.Ui.IsPublic);
        Assert.Single(bench.Data.Bridges.Current.All);
    }

    [AvaloniaFact]
    public async Task Newly_loaded_lists_keep_what_the_search_has_found()
    {
        await using var bench = await OpenPublicAsync();
        Answer(bench, scan => scan.IsSilent(0));
        Answer(bench, scan => scan.Works(1, 60));
        Answer(bench, scan => scan.End());
        var (silent, answering) = (bench.Connection.Scan!.Asked[0], bench.Connection.Scan.Asked[1]);
        bench.Connection.Public = [silent, BridgeSamples.Line(BridgeSamples.Obfs4("198.51.100.61:443", 60))];
        bench.Tell(Home.Homes.Connected());

        await bench.Bridges.LoadCommand.ExecuteAsync(null);

        Assert.Equal([(answering.Raw, "60 ms"), (bench.Connection.Public[1].Raw, "not tested"), (silent.Raw, "no answer")], bench.Bridges.Rows.Select(row => (row.Bridge.Text, Plain(row.Ui.Ping))));
    }

    /// <summary>Of a bridge that came after its start, the tunnel does not know the name, so it answers with a made-up address.</summary>
    [AvaloniaTheory]
    [InlineData(false, "")]
    [InlineData(true, "Home can use only the ones that answer. ")]
    public async Task The_page_says_why_some_bridges_are_not_tested_while_a_tunnel_runs(bool someAnswer, string before)
    {
        await using var bench = await OpenAsync(BridgeSamples.Five);
        bench.Bridges.ScanCommand.Execute(null);
        if (someAnswer) Answer(bench, scan => scan.Works(0, 60));
        Answer(bench, scan => scan.End(inTunnel: true));
        Assert.Equal($"{before}Some bridges behind a website cannot be tested while a tunnel or VPN runs. Stop it, then scan again.", bench.Bridges.Ui.Foot.Text);
    }

    [AvaloniaFact]
    public async Task After_a_search_only_the_public_bridges_that_answer_are_exported()
    {
        await using var bench = await OpenPublicAsync();
        Answer(bench, scan => scan.IsSilent(0));
        Answer(bench, scan => scan.Works(1, 60));
        Answer(bench, scan => scan.End());

        await bench.Bridges.ExportCommand.ExecuteAsync(null);

        Assert.Equal($"{bench.Connection.Scan!.Asked[1].Raw}\n", bench.Files.Written);
    }

    /// <summary>#70: the search must not replace what the user has.</summary>
    [AvaloniaFact]
    public async Task Public_bridges_that_answer_are_put_beside_the_own_ones()
    {
        await using var bench = await OpenPublicAsync(OwnBridges.Empty.With(OwnBridges.Read("obfs4 192.0.2.77")));
        Answer(bench, scan => scan.Works(1, 60));
        Answer(bench, scan => scan.End());
        bench.Tell(Home.Homes.Connected());
        Assert.Equal("“Use only these” reconnects Tor for a moment.", bench.Bridges.Ui.Reconnects);

        Press(bench, BridgesAction.UseOnlyAnswering);

        Assert.Equal(["obfs4 192.0.2.77", bench.Connection.Scan!.Asked[1].Raw], bench.Data.Bridges.Current.All.Select(bridge => bridge.Text));
        Assert.Equal((BridgeUse.Own, false), (bench.Data.Settings.Current.Get(SettingsRegistry.Bridges), bench.Bridges.Ui.IsPublic));
        Press(bench, BridgesAction.Undo);
        Assert.Equal(["obfs4 192.0.2.77"], bench.Data.Bridges.Current.All.Select(bridge => bridge.Text));
    }

    [AvaloniaFact]
    public async Task One_bridge_can_be_tested_alone_and_stays_chosen()
    {
        await using var bench = await OpenAsync();
        bench.Bridges.Chosen.Select(1);
        Press(bench, BridgesAction.Test);
        Answer(bench, scan => scan.Works(0, 25));
        Answer(bench, scan => scan.End());

        Assert.Equal((1, 25), (bench.Connection.Scan!.Asked.Length, bench.Data.Bridges.Current.All[1].Test!.Milliseconds));
        Assert.Equal(["192.0.2.12:9001"], bench.Bridges.Chosen.SelectedItems.Select(row => row!.Ui.Address));
        Assert.Equal("192.0.2.12:9001", bench.Bridges.Ui.Foot.Text);
    }

    /// <summary>Without the signs that nobody sees.</summary>
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Trim('\u2066', '\u2069');

    private static string Addresses(AppBench bench) => string.Join(' ', bench.Bridges.Rows.Select(row => row.Ui.Address));

    private static void Answer(AppBench bench, Action<FakeScan> answer)
    {
        answer(bench.Connection.Scan!);
        bench.Settle();
    }

    private static void Press(AppBench bench, BridgesAction action)
    {
        bench.Bridges.DoCommand.Execute(bench.Bridges.Ui.Foot.Buttons.Single(button => button.Action == action));
        bench.Settle();
    }

    private static async Task<AppBench> OpenAsync(OwnBridges? own = null)
    {
        var bench = await AppBench.OpenAsync();
        bench.Data.Bridges.Update(_ => own ?? BridgeSamples.Five);
        bench.Connection.Public = [.. BridgeSamples.Many(5).Split('\n').Select(BridgeSamples.Line)];
        bench.Show();
        return bench;
    }

    /// <summary>With nothing usable in the own list, so that a scan goes to the public ones.</summary>
    private static async Task<AppBench> OpenPublicAsync(OwnBridges? own = null)
    {
        var bench = await OpenAsync(own ?? OwnBridges.Empty);
        bench.Bridges.ScanCommand.Execute(null);
        bench.Settle();
        return bench;
    }
}
