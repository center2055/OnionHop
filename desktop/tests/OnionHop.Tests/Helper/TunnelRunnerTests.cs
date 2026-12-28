using OnionHop.Helper;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>What the helper does for a tunnel from its start to its end.</summary>
public sealed class TunnelRunnerTests
{
    private static readonly HelperEvent Done = new HelperEvent.Done();
    private static readonly HelperEvent Starting = State(TunnelState.Starting);
    private static readonly HelperEvent Running = State(TunnelState.Running);
    private static readonly HelperEvent Off = State(TunnelState.Off);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tunnel_goes_up_and_down_without_a_trace()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        for (var round = 0; round < 3; round++)
        {
            Assert.Equal([Starting, Running, Done], await lab.AskAsync(Start(HelperLab.Plan("geoip-xx"))));
            Assert.True(lab.Computer is { Adapter: true, Rules: true });

            Assert.Equal([Off, Done], await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false)));
            lab.NothingIsLeft();
        }
    }

    /// <summary>A power cut can come at any moment.</summary>
    [Fact]
    public async Task Every_change_is_written_down_before_it_is_made()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await lab.StartAsync();

        Assert.Contains("run, journal: Files TunnelProgram end", lab.Computer.Calls.All);
        Assert.Contains("add rules, journal: Files TunnelProgram FirewallRules end", lab.Computer.Calls.All);
    }

    /// <summary>3.x gave it another name each time, and Windows then took it for a new network.</summary>
    [Fact]
    public async Task The_adapter_has_the_same_name_at_every_connect()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await lab.StartAsync();
        await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));
        await lab.StartAsync();

        Assert.All(lab.Computer.Configs, config => Assert.Equal("OnionHop", config.GetProperty("inbounds")[0].GetProperty("interface_name").GetString()));
        Assert.Equal(2, lab.Computer.Configs.Count);
    }

    /// <summary>Windows starts some programs under the short form of their path, and a rule for the long one alone would miss them.</summary>
    [Fact]
    public async Task A_program_is_also_known_by_the_short_form_of_its_path()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has short forms of a path.");
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        const string known = @"C:\Program Files\Mail\mail.exe", odd = @"C:\Tools\notes.exe";
        lab.Computer.ShortPaths[known] = @"C:\PROGRA~1\Mail\mail.exe";
        lab.Computer.ShortPaths[odd] = @"C:\Another\Tools\NOTES~1.EXE";

        await lab.AskAsync(Start(HelperLab.Plan() with
        {
            Apps = [new(new(MatchKind.ExactPath, known), TrafficPath.Direct, null), new(new(MatchKind.ExactPath, odd), TrafficPath.Direct, null)],
        }));

        var config = Assert.Single(lab.Computer.Configs).GetRawText();
        Assert.Contains("PROGRA~1", config, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOTES~1", config, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>First the words on Windows, then those on a Linux with IPv6 switched off (E1).</summary>
    [Theory]
    [InlineData("set ipv6 address: Element not found.")]
    [InlineData("add address fdfe:dcba:9876::1/126: permission denied")]
    public async Task A_refused_IPv6_address_is_left_out_at_the_next_try_issue_81(string words)
    {
        await using var lab = new HelperLab();
        (lab.Computer.RefusesIpv6, lab.Computer.WordsAboutIpv6) = (true, words);
        await lab.WelcomeAsync();

        var heard = await lab.AskAsync(Start(HelperLab.Plan()));

        Assert.Equal([Starting, new HelperEvent.CoreExited(1, CoreProblem.Ipv6AddressRefused), Running, Done], heard);
        Assert.Equal(1, lab.Computer.Configs[^1].GetProperty("inbounds")[0].GetProperty("address").GetArrayLength());
    }

    /// <summary>In 3.x this refusal could also come at a restart, and then the restart canceled itself.</summary>
    [Fact]
    public async Task A_refused_IPv6_address_does_not_end_a_restart_issue_81()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.RefusesIpv6 = true;

        lab.Computer.Core!.End(2);
        var heard = await lab.HearUntilAsync(happened => happened.Equals(Running));
        lab.Computer.Core.End(2);
        var again = await lab.HearUntilAsync(happened => happened.Equals(Running));

        Assert.Equal([Exited(2), Starting, new HelperEvent.CoreExited(1, CoreProblem.Ipv6AddressRefused), Running], heard);
        Assert.Equal([Exited(2), Starting, Running], again);
    }

    /// <summary>Windows says it in its own language, here in German.</summary>
    [Fact]
    public async Task The_adapter_of_the_last_session_gets_time_to_go()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.StartsWithOldAdapter = 2;
        lab.TimeRuns = true;

        var heard = await lab.AskAsync(Start(HelperLab.Plan()));

        var stillThere = new HelperEvent.CoreExited(1, CoreProblem.AdapterStillThere);
        Assert.Equal([Starting, stillThere, stillThere, Running, Done], heard);
    }

    /// <summary>systemd-networkd does that when it starts anew. Everything went out past the tunnel then, and it still said "connected".</summary>
    [Fact]
    public async Task Routes_that_another_program_has_removed_come_back_with_a_new_tunnel_program()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.RoutesAreGone = true;

        lab.TimeRuns = true;
        var heard = await lab.HearUntilAsync(happened => happened.Equals(Running));

        Assert.Equal([Exited(-1), Starting, Running], heard);
        Assert.Equal(2, lab.Computer.Configs.Count);
    }

    /// <summary>The service of nftables empties all of it when it starts.</summary>
    [Fact]
    public async Task Rules_that_another_program_has_removed_are_put_back_without_a_new_start()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.Rules = false;

        await Patience.UntilAsync(() =>
        {
            lab.PassTheTimeBetweenLooks();
            return lab.Computer.Rules;
        });

        Assert.Single(lab.Computer.Configs);
    }

    [Fact]
    public async Task An_adapter_that_never_goes_ends_the_start_with_the_real_reason()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.StartsWithOldAdapter = int.MaxValue;
        lab.TimeRuns = true;

        var heard = await lab.AskAsync(Start(HelperLab.Plan()));

        Assert.Contains("bereits vorhanden", Assert.IsType<HelperEvent.Failed>(heard[^1]).Detail, StringComparison.Ordinal);
        lab.NothingIsLeft();
    }

    /// <summary>Not "it did not start", but why (3.11.1).</summary>
    [Fact]
    public async Task A_failed_start_says_the_real_reason_and_leaves_nothing()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.RefusesEveryStart = true;

        var heard = await lab.AskAsync(Start(HelperLab.Plan("geoip-xx")));

        Assert.Equal([Starting, Exited(1), Off, new HelperEvent.Failed(HelperProblem.TunnelDidNotStart, FakeComputer.RealReason)], heard);
        lab.NothingIsLeft();
    }

    /// <summary>A program that runs proves nothing: names can still go past the tunnel.</summary>
    [Theory]
    [InlineData(true, false, "Names do not come from the tunnel after 60 seconds.")]
    [InlineData(false, true, "The tunnel program did not come up after 60 seconds.")]
    public async Task It_only_counts_when_a_name_comes_from_the_tunnel(bool saysThatItRuns, bool names, string reason)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.SaysThatItRuns = saysThatItRuns;
        lab.Computer.NamesComeFromTunnel = names;
        lab.TimeRuns = true;

        var heard = await lab.AskAsync(Start(HelperLab.Plan()));

        Assert.Equal([Starting, Off], heard.Take(2));
        Assert.StartsWith(reason, Assert.IsType<HelperEvent.Failed>(heard[^1]).Detail, StringComparison.Ordinal);
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task A_broken_site_list_is_left_out_and_named_issue_68()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.RefusesLists = lists => lists.Contains("geoip-bb") || lists.Contains("geosite-dd");

        var heard = await lab.AskAsync(Start(HelperLab.Plan("geoip-aa", "geoip-bb", "geosite-cc", "geosite-dd", "geosite-ee")));

        Assert.Equal([new HelperEvent.ListLeftOut("geosite-dd"), new HelperEvent.ListLeftOut("geoip-bb")], heard.Where(e => e is HelperEvent.ListLeftOut).OrderByDescending(e => e.ToString()));
        Assert.Equal([Starting, Running, Done], heard.TakeLast(3));
        Assert.Equal(["geoip-aa", "geosite-cc", "geosite-ee"], ListsOf(lab));
    }

    /// <summary>A category of addresses alone makes sing-box refuse the whole file, but only together with a country. Then the country stays.</summary>
    [Fact]
    public async Task Of_two_lists_that_do_not_fit_together_the_category_goes()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.RefusesLists = lists => lists.Contains("geoip-aa") && lists.Contains("geosite-bb");

        var heard = await lab.AskAsync(Start(HelperLab.Plan("geosite-bb", "geoip-aa")));

        Assert.Equal([new HelperEvent.ListLeftOut("geosite-bb"), Starting, Running, Done], heard);
        Assert.Equal(["geoip-aa"], ListsOf(lab));
    }

    [Fact]
    public async Task No_list_is_blamed_when_the_configuration_is_refused_without_them()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.RefusesLists = _ => true;

        var heard = await lab.AskAsync(Start(HelperLab.Plan("geoip-aa", "geosite-bb")));

        Assert.StartsWith("The configuration is refused: FATAL", Assert.IsType<HelperEvent.Failed>(Assert.Single(heard)).Detail, StringComparison.Ordinal);
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task A_new_plan_takes_the_place_of_the_old_one()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-aa");
        var old = lab.Computer.Core!;

        var heard = await lab.AskAsync(Start(HelperLab.Plan("geoip-bb")));

        Assert.Equal([Starting, Running, Done], heard);
        Assert.True(old.WasKilled);
        Assert.Equal(["geoip-bb"], ListsOf(lab));
        Assert.Single(lab.TunnelFolders);
    }

    [Fact]
    public async Task A_new_plan_that_is_refused_leaves_the_tunnel_as_it_is()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-aa");
        var old = lab.Computer.Core!;
        lab.Computer.RefusesLists = _ => true;

        var heard = await lab.AskAsync(Start(HelperLab.Plan("geoip-bb")));

        Assert.IsType<HelperEvent.Failed>(Assert.Single(heard));
        Assert.False(old.WasKilled);
        Assert.Single(lab.TunnelFolders);

        lab.Computer.RefusesLists = _ => false;
        old.End(3);
        Assert.Equal([Exited(3), Starting, Running], await lab.HearUntilAsync(happened => happened.Equals(Running)));
        Assert.Equal(["geoip-aa"], ListsOf(lab));
    }

    /// <summary>The app hears it before the new start, because programs can be outside of the tunnel in between.</summary>
    [Fact]
    public async Task A_tunnel_program_that_ends_by_itself_is_started_again()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();

        for (var round = 0; round < 3; round++)
        {
            lab.Computer.Core!.End(7);
            Assert.Equal([Exited(7), Starting, Running], await lab.HearUntilAsync(happened => happened.Equals(Running)));
        }

        lab.Computer.Core!.End(7);
        Assert.Equal([Exited(7), Off], await lab.HearUntilAsync(happened => happened.Equals(Off)));
        lab.NothingIsLeft();
    }

    /// <summary>The program knows nothing of its last run and gives out the first address of its range again, now for another site.</summary>
    [Fact]
    public async Task After_a_restart_no_address_means_another_site_than_before()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        for (var round = 0; round < TunnelRunner.RestartsPerMinute; round++)
        {
            lab.Computer.Core!.End(7);
            await lab.HearUntilAsync(happened => happened.Equals(Running));
        }

        // The app counts one further for its next plan.
        await lab.AskAsync(Start(HelperLab.Plan() with { FakeAddressEpoch = (byte)(HelperLab.Plan().FakeAddressEpoch + 1) }));

        var ranges = lab.Computer.Configs.Select(config => config.GetProperty("dns").GetProperty("servers")[0]).ToList();
        Assert.Equal(TunnelRunner.RestartsPerMinute + 2, ranges.Select(range => range.GetProperty("inet4_range").GetString()).Distinct().Count());
        Assert.Equal(ranges.Count, ranges.Select(range => range.GetProperty("inet6_range").GetString()).Distinct().Count());
    }

    [Fact]
    public async Task After_a_minute_the_restarts_are_counted_anew()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();

        for (var round = 0; round < 8; round++)
        {
            lab.Computer.Core!.End(7);
            await lab.HearUntilAsync(happened => happened.Equals(Running));
            lab.Clock.Advance(TimeSpan.FromSeconds(21));
        }
    }

    [Fact]
    public async Task Restarts_that_fail_count_too()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.RefusesEveryStart = true;

        lab.Computer.Core!.End(7);

        Assert.Equal([Exited(7), Starting, Exited(1), Exited(1), Exited(1), Off], await lab.HearUntilAsync(happened => happened.Equals(Off)));
        lab.NothingIsLeft();
    }

    /// <summary>One start takes as long as the minute in which they are counted, so counting alone would go on forever.</summary>
    [Fact]
    public async Task A_restart_that_neither_comes_up_nor_ends_is_given_up()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.SaysThatItRuns = false;
        lab.TimeRuns = true;

        lab.Computer.Core!.End(7);

        Assert.Equal([Exited(7), Starting, Off], await lab.HearUntilAsync(happened => happened.Equals(Off)));
        lab.NothingIsLeft();
    }

    /// <summary>The starts of one try are not counted. The app waits for its answers meanwhile, and that has to end some time.</summary>
    [Fact]
    public async Task All_starts_of_a_restart_together_have_a_limit()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.StartsWithOldAdapter = int.MaxValue;
        lab.Computer.BeforeRefusal = () => Task.Delay(TimeSpan.FromSeconds(50), lab.Clock);
        lab.TimeRuns = true;
        var begin = lab.Clock.GetUtcNow();

        lab.Computer.Core!.End(7);
        var heard = await lab.HearUntilAsync(happened => happened.Equals(Off));

        Assert.Equal(2, heard.Count(happened => happened is HelperEvent.CoreExited { Problem: CoreProblem.AdapterStillThere }));
        Assert.InRange(lab.Clock.GetUtcNow() - begin, TimeSpan.FromSeconds(110), TunnelRunner.RestartLimit + TimeSpan.FromSeconds(10));
        lab.NothingIsLeft();
    }

    /// <summary>The command ends the restart before anybody has looked at its plan. Nobody would start the old one again.</summary>
    [Fact]
    public async Task A_restart_that_a_refused_plan_has_ended_leaves_nothing()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-xx");
        lab.Computer.NamesComeFromTunnel = false;
        lab.Computer.Core!.End(7);
        await lab.HearUntilAsync(happened => happened.Equals(Starting));

        var heard = await lab.AskAsync(Start(HelperLab.Plan() with { EnginePaths = ["tor.exe"] }));

        Assert.Equal([Off, new HelperEvent.Failed(HelperProblem.PlanRefused, "The plan is refused: EnginePath.")], heard);
        lab.NothingIsLeft();
        lab.Computer.NamesComeFromTunnel = true;
        await lab.StartAsync();
    }

    /// <summary>What ends in the middle of a check still has its folder open, and the site lists must not stay on the disk.</summary>
    [Fact]
    public async Task A_stop_during_the_check_of_the_configuration_leaves_nothing()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.ChecksHang = true;
        await lab.SendAsync(Start(HelperLab.Plan("geoip-xx")));
        while (await lab.HearAsync() is not HelperEvent.LogLine) continue;

        await lab.SendAsync(new HelperCommand.StopTunnel(KeepBlock: false));

        Assert.Equal(HelperProblem.TunnelDidNotStart, Assert.IsType<HelperEvent.Failed>((await lab.AnswerAsync())[^1]).Problem);
        Assert.Equal([Done], await lab.AnswerAsync());
        lab.NothingIsLeft();
    }

    /// <summary>Nobody has asked for this undoing, so no answer can carry what went wrong.</summary>
    [Fact]
    public async Task What_stays_after_the_last_restart_is_named()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        lab.Computer.RefusesEveryStart = true;
        lab.Computer.FirewallWorks = false;

        lab.Computer.Core!.End(7);

        var said = new List<HelperEvent>();
        for (var heard = await lab.HearAsync(); !heard.Equals(Off); heard = await lab.HearAsync()) said.Add(heard);
        Assert.Equal(new HelperEvent.NotUndone("FirewallRules: The firewall is off."), said[^1]);
    }

    /// <summary>The next connect begins with a Tor that is not ready, and then a rule for a country would keep every name waiting.</summary>
    [Fact]
    public async Task A_stopped_tunnel_forgets_that_Tor_was_ready()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-xx");
        await lab.AskAsync(new HelperCommand.TorReady(true));

        await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));
        await lab.StartAsync("geoip-xx");

        Assert.Equal(["waiting", "ready", "waiting"], lab.Computer.ToldAboutTor);
    }

    /// <summary>It begins with "not ready" at every start and forgets what it was told.</summary>
    [Fact]
    public async Task The_tunnel_program_hears_after_every_start_whether_Tor_is_ready()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await lab.StartAsync("geoip-xx");
        await lab.AskAsync(new HelperCommand.TorReady(true));
        lab.Computer.Core!.End(1);
        await lab.HearUntilAsync(happened => happened.Equals(Running));
        await lab.StartAsync("geoip-xx");
        await lab.AskAsync(new HelperCommand.TorReady(false));

        Assert.Equal(["waiting", "ready", "ready", "ready", "waiting"], lab.Computer.ToldAboutTor);
    }

    [Fact]
    public async Task Without_a_rule_for_a_country_or_range_nobody_is_told_about_Tor()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await lab.StartAsync("geosite-xx");

        Assert.Equal([Done], await lab.AskAsync(new HelperCommand.TorReady(true)));
        Assert.Empty(lab.Computer.ToldAboutTor);
    }

    [Fact]
    public async Task A_word_about_Tor_that_does_not_arrive_is_no_success()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-xx");
        lab.Computer.TakesWordAboutTor = false;

        Assert.IsType<HelperEvent.Failed>(Assert.Single(await lab.AskAsync(new HelperCommand.TorReady(true))));
    }

    /// <summary>Some people have switched the firewall of Windows off.</summary>
    [Fact]
    public async Task Without_a_firewall_the_tunnel_runs_all_the_same()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.FirewallWorks = false;
        var plan = HelperLab.Plan();

        await lab.AskAsync(Start(plan with { AllowLocalNetwork = true, Names = plan.Names with { HomeSuffixes = ["corp.example"] } }));

        Assert.True(lab.Computer.Adapter);
        Assert.Equal("corp.example", lab.Computer.SearchDomain);
    }

    [Theory]
    [InlineData(true, "corp.example")]
    [InlineData(false, null)]
    public async Task The_adapter_gets_the_search_domain_of_a_network_that_is_allowed(bool allowed, string? domain)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var plan = HelperLab.Plan();

        await lab.AskAsync(Start(plan with { AllowLocalNetwork = allowed, Names = plan.Names with { HomeSuffixes = ["corp.example", "lab.example"] } }));

        Assert.Equal(domain, lab.Computer.SearchDomain);
    }

    /// <summary>These lines name the sites that somebody visits.</summary>
    [Fact]
    public async Task What_the_tunnel_program_says_goes_to_the_app_and_into_no_file()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.SendAsync(Start(HelperLab.Plan()));
        var lines = new List<string>();
        HelperEvent heard;
        do
        {
            heard = await lab.HearAsync();
            if (heard is HelperEvent.LogLine line) lines.Add(line.Text);
        }
        while (!heard.Equals(Done));

        Assert.Contains("INFO[0000] sing-box started (0.27s)", lines);
        Assert.DoesNotContain(Directory.EnumerateFiles(lab.Data, "*", SearchOption.AllDirectories).Where(file => !file.EndsWith("lock", StringComparison.Ordinal)), file => File.ReadAllText(file).Contains("INFO", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_changed_tunnel_program_is_refused_and_nothing_starts()
    {
        await using var lab = new HelperLab();
        Directory.CreateDirectory(lab.Beside);
        await File.WriteAllTextAsync(Path.Combine(lab.Beside, "box"), "another program", Cancel);
        await lab.WelcomeAsync();

        var heard = await lab.AskAsync(Start(HelperLab.Plan()));

        Assert.Equal(HelperProblem.CoreNotTrusted, Assert.IsType<HelperEvent.Failed>(Assert.Single(heard)).Problem);
        Assert.Null(lab.Computer.Core);
    }

    private static HelperCommand.StartTunnel Start(RoutingPlan plan) => new HelperCommand.StartTunnel(plan, Block: false);

    private static HelperEvent.StateChanged State(TunnelState tunnel) => new HelperEvent.StateChanged(new HelperState(tunnel, BlockState.Off, BlocksOnlyApps: false, TorOnly: false));

    private static HelperEvent.CoreExited Exited(int code) => new HelperEvent.CoreExited(code, CoreProblem.Unknown);

    /// <summary>In the configuration of the last start.</summary>
    private static string[] ListsOf(HelperLab lab) =>
        [.. lab.Computer.Configs[^1].GetProperty("route").GetProperty("rule_set").EnumerateArray().Select(list => list.GetProperty("tag").GetString()!)];
}
