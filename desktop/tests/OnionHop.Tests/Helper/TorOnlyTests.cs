using System.Text.Json;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>Tor-only mode (#94): it writes down first what it changes, restores exactly that, and 3.13 and V4 undo each other's.</summary>
public sealed class TorOnlyTests
{
    private static readonly string Tor = Path.GetFullPath("/OnionHop/tor/tor.exe");
    private static readonly string Bridges = Path.GetFullPath("/OnionHop/tor/lyrebird.exe");

    private static readonly HelperCommand On = new HelperCommand.SetTorOnly(true, [Tor, Bridges]);
    private static readonly HelperCommand Off = new HelperCommand.SetTorOnly(false, []);

    /// <summary>As 3.13 writes it.</summary>
    private const string RecordOfOldVersion = """
        {
          "EnabledUtc": "2026-07-01T10:20:30.1234567+00:00",
          "OutboundActions": {
            "Domain": "NotConfigured",
            "Private": "Allow",
            "Public": "Block"
          },
          "DisabledRules": [
            "Browser",
            "Game\u0027s rule"
          ]
        }
        """;

    [Fact]
    public async Task Switched_on_only_the_programs_of_Tor_get_out_and_switched_off_everything_is_as_before()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var before = lab.Computer.Firewall.Lines;

        Assert.Equal(TorOnlyState.On, await SwitchAsync(lab, On));

        Assert.Equal([Tor, Bridges, Path.Combine(lab.Core, "3.99.0", "box")], lab.Computer.Firewall.OfMode);
        Assert.All(lab.Computer.Firewall.Others.Values, Assert.False);
        Assert.All(lab.Computer.Firewall.Outbound.Values, action => Assert.Equal("Block", action));

        Assert.Equal(TorOnlyState.Off, await SwitchAsync(lab, Off));

        Assert.Equal(before, lab.Computer.Firewall.Lines);
        Assert.Null(lab.Computer.Firewall.Record);
    }

    /// <summary>A power cut in the middle must not leave a firewall that nobody can put back.</summary>
    [Fact]
    public async Task What_is_changed_is_written_down_first()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await SwitchAsync(lab, On);

        Assert.Equal(["ask", "write down", "allow", "others off", "close"], CallsOf(lab));
    }

    /// <summary>The names of its fields and the words in it are those of 3.13, or that version would never switch the rules on again.</summary>
    [Fact]
    public async Task The_record_is_that_of_3_x()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await SwitchAsync(lab, On);

        var record = JsonDocument.Parse(lab.Computer.Firewall.Record!).RootElement;
        Assert.Equal(["EnabledUtc", "OutboundActions", "DisabledRules", "EnabledBy"], record.EnumerateObject().Select(field => field.Name));
        Assert.Equal(lab.Clock.GetUtcNow(), record.GetProperty("EnabledUtc").GetDateTimeOffset());
        Assert.Equal(["Domain NotConfigured", "Private Allow", "Public Block"], record.GetProperty("OutboundActions").EnumerateObject().Select(network => $"{network.Name} {network.Value.GetString()}"));
        Assert.Equal(["Browser", "Game's rule"], record.GetProperty("DisabledRules").EnumerateArray().Select(rule => rule.GetString()));
    }

    [Fact]
    public async Task What_3_x_has_switched_on_is_undone_exactly()
    {
        await using var lab = new HelperLab();
        var before = lab.Computer.Firewall.Lines;
        SwitchOnAsOldVersion(lab);
        Assert.Equal(TorOnlyState.On, (await lab.WelcomeAsync()).State.TorOnly);

        await SwitchAsync(lab, Off);

        Assert.Equal(before, lab.Computer.Firewall.Lines);
    }

    /// <summary>
    /// The setup of a preview reads this as text, to leave the mode of an OnionHop 3 as it is and to switch off its own. Who takes
    /// other programs into a mode that is on does not take it over.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task The_record_says_whether_V4_has_switched_it_on(bool byOldVersion, bool isOurs)
    {
        await using var lab = new HelperLab();
        if (byOldVersion) SwitchOnAsOldVersion(lab);
        await lab.WelcomeAsync();

        await SwitchAsync(lab, On);

        Assert.Equal(isOurs, lab.Computer.Firewall.Record!.Contains("\"EnabledBy\": \"OnionHop 4\"", StringComparison.Ordinal));
    }

    /// <summary>The second time everything is closed already, and that is not what was there before.</summary>
    [Fact]
    public async Task Switched_on_twice_it_still_knows_what_was_there_first()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var before = lab.Computer.Firewall.Lines;
        await SwitchAsync(lab, On);
        lab.Computer.Firewall.Others["New program"] = true;

        await SwitchAsync(lab, On);

        Assert.False(lab.Computer.Firewall.Others["New program"]);
        await SwitchAsync(lab, Off);
        Assert.Equal(before.Append("New program: True").Order(StringComparer.Ordinal), lab.Computer.Firewall.Lines.Order(StringComparer.Ordinal));
    }

    /// <summary>The uninstaller asks for this on every computer.</summary>
    [Fact]
    public async Task A_firewall_that_somebody_has_closed_himself_is_left_alone()
    {
        await using var lab = new HelperLab();
        foreach (var network in lab.Computer.Firewall.Outbound.Keys) lab.Computer.Firewall.Outbound[network] = "Block";
        var before = lab.Computer.Firewall.Lines;
        Assert.Equal(TorOnlyState.Off, (await lab.WelcomeAsync()).State.TorOnly);

        await SwitchAsync(lab, Off);

        Assert.Equal(before, lab.Computer.Firewall.Lines);
        Assert.Empty(CallsOf(lab));
    }

    /// <summary>Somebody has deleted the file. The rules of the mode show that it was on.</summary>
    [Fact]
    public async Task Without_the_record_everybody_gets_out_again()
    {
        await using var lab = new HelperLab();
        SwitchOnAsOldVersion(lab);
        lab.Computer.Firewall.Record = null;
        await lab.WelcomeAsync();

        await SwitchAsync(lab, Off);

        Assert.All(lab.Computer.Firewall.Outbound.Values, action => Assert.Equal("Allow", action));
        Assert.Empty(lab.Computer.Firewall.OfMode);
    }

    [Theory]
    [InlineData("allow")]
    [InlineData("others off")]
    [InlineData("close")]
    public async Task If_a_part_of_it_fails_nothing_is_changed(string fails)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var before = lab.Computer.Firewall.Lines;
        lab.Computer.Firewall.Fails = fails;

        Assert.Equal(HelperProblem.TorOnlyRefused, (await RefusedAsync(lab, On)).Problem);

        Assert.Equal(before, lab.Computer.Firewall.Lines);
        Assert.Null(lab.Computer.Firewall.Record);
    }

    /// <summary>It looks as if it were on, and Windows does what the company says.</summary>
    [Fact]
    public async Task A_firewall_that_a_company_sets_is_told_and_left_as_it_was()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.Firewall.IsSetByCompany = true;
        var before = lab.Computer.Firewall.Lines;

        Assert.Contains("Somebody else decides", (await RefusedAsync(lab, On)).Detail, StringComparison.Ordinal);

        Assert.Equal(before, lab.Computer.Firewall.Lines);
    }

    /// <summary>"On" is what can be read afterwards, and not that every command has worked.</summary>
    [Fact]
    public async Task A_firewall_that_lets_others_out_all_the_same_is_told_and_left_as_it_was()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.Firewall.OnlySaysSo = true;
        var before = lab.Computer.Firewall.Lines;

        Assert.Equal("The firewall still lets other programs out.", (await RefusedAsync(lab, On)).Detail);

        Assert.Equal(before, lab.Computer.Firewall.Lines);
        Assert.Null(lab.Computer.Firewall.Record);
    }

    [Fact]
    public async Task A_firewall_that_is_switched_off_is_told_before_anything_is_changed()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.Firewall.SwitchedOff.Add("Private");

        Assert.Contains("is off (Private)", (await RefusedAsync(lab, On)).Detail, StringComparison.Ordinal);

        Assert.Equal(["ask"], CallsOf(lab));
    }

    [Theory]
    [InlineData("open")]
    [InlineData("others on")]
    public async Task What_cannot_be_put_back_is_told_and_stays_written_down(string fails)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var before = lab.Computer.Firewall.Lines;
        await SwitchAsync(lab, On);
        lab.Computer.Firewall.Fails = fails;

        Assert.Equal(HelperProblem.NotUndone, (await RefusedAsync(lab, Off)).Problem);

        Assert.NotNull(lab.Computer.Firewall.Record);
        lab.Computer.Firewall.Fails = null;
        await SwitchAsync(lab, Off);
        Assert.Equal(before, lab.Computer.Firewall.Lines);
    }

    /// <summary>One thing that Windows does not take back must not keep the other programs locked out.</summary>
    [Fact]
    public async Task The_rules_of_others_come_back_also_if_something_else_does_not()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await SwitchAsync(lab, On);
        lab.Computer.Firewall.Fails = "open";

        await RefusedAsync(lab, Off);

        Assert.Equal([true, true, false], lab.Computer.Firewall.Others.Values);
    }

    /// <summary>For example after an update with other programs. Whoever has closed his computer does not want it opened by a mistake.</summary>
    [Theory]
    [InlineData("allow")]
    [InlineData("others off")]
    [InlineData("close")]
    public async Task A_mode_that_is_on_stays_on_if_switching_it_on_again_fails(string fails)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var before = lab.Computer.Firewall.Lines;
        await SwitchAsync(lab, On);
        lab.Computer.Firewall.Fails = fails;

        Assert.Equal(HelperProblem.TorOnlyRefused, (await RefusedAsync(lab, On)).Problem);

        Assert.Equal(TorOnlyState.On, lab.Computer.Firewall.TorOnly);
        lab.Computer.Firewall.Fails = null;
        await SwitchAsync(lab, Off);
        Assert.Equal(before, lab.Computer.Firewall.Lines);
    }

    /// <summary>The Windows firewall refuses rules with short paths below the folder of a user (#96).</summary>
    [Fact]
    public async Task Rules_have_only_long_paths()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var odd = $@"{Path.GetPathRoot(Tor)}My ~1 folder\tor.exe";

        await SwitchAsync(lab, new HelperCommand.SetTorOnly(true, [Tor, $@"{Path.GetPathRoot(Tor)}Users\SOME~1\tor.exe", $@"{Path.GetPathRoot(Tor)}tor\CONJUR~2.EXE", odd]));

        Assert.Equal([Tor, odd], lab.Computer.Firewall.OfMode[..2]);
        Assert.Equal(3, lab.Computer.Firewall.OfMode.Count);
    }

    /// <summary>Without its rule the adapter is closed, and nothing would get to Tor. It is a new one at each start.</summary>
    [Fact]
    public async Task A_tunnel_gets_out_while_the_mode_is_on()
    {
        await using var lab = new HelperLab();
        SwitchOnAsOldVersion(lab);
        await lab.WelcomeAsync();

        await lab.StartAsync();

        Assert.Contains("adapter OnionHop", lab.Computer.Firewall.OfMode);
        Assert.Contains(Path.Combine(lab.Core, "3.99.0", "box"), lab.Computer.Firewall.OfMode);
        Assert.Equal(TorOnlyState.On, lab.Computer.Firewall.TorOnly);
    }

    [Fact]
    public async Task Without_the_mode_a_tunnel_leaves_the_rules_alone()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await lab.StartAsync();

        Assert.Empty(CallsOf(lab));
    }

    /// <summary>Neither the end of a tunnel nor "Repair" nor the end of the helper switches it off. Only the user does.</summary>
    [Fact]
    public async Task It_stays_on_whatever_ends()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await SwitchAsync(lab, On);
        await lab.StartAsync();

        await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));
        await lab.AskAsync(new HelperCommand.Repair(OfOldVersion: false));
        await lab.AskAsync(new HelperCommand.Quit());
        await lab.WaitForEndAsync();

        Assert.Equal(TorOnlyState.On, lab.Computer.Firewall.TorOnly);
    }

    [Fact]
    public async Task Whatever_others_do_to_the_firewall_is_told()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await SwitchAsync(lab, On);

        lab.Computer.Firewall.Outbound["Private"] = "Allow";
        lab.PassTheTimeBetweenLooks();

        Assert.Equal(TorOnlyState.Damaged, Assert.IsType<HelperEvent.StateChanged>((await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged))[^1]).State.TorOnly);
    }

    [Fact]
    public async Task A_list_that_could_be_no_programs_is_refused()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        Assert.Equal(HelperProblem.TorOnlyRefused, (await RefusedAsync(lab, new HelperCommand.SetTorOnly(true, ["tor.exe"]))).Problem);
        Assert.Equal(HelperProblem.TorOnlyRefused, (await RefusedAsync(lab, new HelperCommand.SetTorOnly(true, []))).Problem);
        Assert.Empty(CallsOf(lab));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, 1, true)]
    [InlineData(1, 1, true)]
    [InlineData(1, 0, false)]
    [InlineData(0, 1, false)]
    public void A_firewall_that_is_off_lets_everybody_out(int? isOn, int? outbound, bool letsNobodyOut) => Assert.Equal(letsNobodyOut, TorOnlyMode.LetsNobodyOut(isOn, outbound));

    private static void SwitchOnAsOldVersion(HelperLab lab)
    {
        var wall = lab.Computer.Firewall;
        wall.Record = RecordOfOldVersion;
        wall.OfMode.Add(Tor);
        foreach (var rule in wall.Others.Keys.ToList()) wall.Others[rule] = false;
        foreach (var network in wall.Outbound.Keys) wall.Outbound[network] = "Block";
    }

    private static IEnumerable<string> CallsOf(HelperLab lab) => lab.Computer.Calls.All.Where(call => call.StartsWith("firewall: ", StringComparison.Ordinal)).Select(call => call["firewall: ".Length..]);

    /// <returns>What the app has heard of the mode at the end.</returns>
    private static async Task<TorOnlyState> SwitchAsync(HelperLab lab, HelperCommand command)
    {
        var heard = await lab.AskAsync(command);
        Assert.IsType<HelperEvent.Done>(heard[^1]);
        return heard.OfType<HelperEvent.StateChanged>().LastOrDefault()?.State.TorOnly ?? lab.Computer.Firewall.TorOnly;
    }

    private static async Task<HelperEvent.Failed> RefusedAsync(HelperLab lab, HelperCommand command) => Assert.IsType<HelperEvent.Failed>((await lab.AskAsync(command))[^1]);
}
