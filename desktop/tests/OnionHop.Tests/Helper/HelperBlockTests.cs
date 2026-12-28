using OnionHop.Helper;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>The block of the helper: when it comes, that nothing but the user takes it away, and that it is looked after.</summary>
public sealed class HelperBlockTests
{
    private static readonly HelperEvent Done = new HelperEvent.Done();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Between two of these steps nothing may get out, and "on" is a word of Windows and not of ours (3.8.3).</summary>
    [Fact]
    public async Task The_block_stands_and_was_read_back_before_anything_of_a_tunnel_starts()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        var said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));

        Assert.Equal([State(TunnelState.Off), State(TunnelState.Starting), State(TunnelState.Running), Done], said);
        Assert.Equal(
            ["check", "read the block", "block with adapter 0", "read the block", "run", "read the block", "block with adapter 7", "read the block", "add rules"],
            Steps(lab).SkipWhile(call => call != "check"));
    }

    /// <summary>Windows gives the adapter the same number again, and a block that fits is not touched.</summary>
    [Fact]
    public async Task A_restart_of_the_tunnel_program_leaves_the_block_alone()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();

        lab.Computer.Core!.End(1);
        await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged { State: { Tunnel: TunnelState.Running, Blocking: BlockState.On } });

        Assert.Equal(2, lab.Computer.Block.Requests.Count);
    }

    /// <summary>A block that is not there must never be called one, and a tunnel without it was not asked for.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_block_there_is_no_tunnel(bool onlySaysSo)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        (lab.Computer.Block.OnlySaysSo, lab.Computer.Block.TakesNothing) = (onlySaysSo, !onlySaysSo);

        var said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));

        Assert.Equal(HelperProblem.BlockNotConfirmed, Assert.IsType<HelperEvent.Failed>(Assert.Single(said)).Problem);
        Assert.Null(lab.Computer.Core);
        Assert.False(lab.Computer.Block.HasSign);
        lab.NothingIsLeft();
    }

    /// <summary>With the adapter in it the block is another one, and that one has to be read back as well.</summary>
    [Fact]
    public async Task A_block_that_fails_once_the_adapter_is_there_ends_the_start_and_stays_closed()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.WhenStarted = () => lab.Computer.Block.TakesNothing = true;

        var said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));

        Assert.Equal(HelperProblem.BlockNotConfirmed, Assert.IsType<HelperEvent.Failed>(said[^1]).Problem);
        Assert.NotNull(lab.Computer.Block.Standing);
        lab.NothingIsLeft();
    }

    /// <summary>Then this computer is offline, and only who knows of the block can offer a button that helps (3.8.3).</summary>
    [Fact]
    public async Task A_block_that_fails_halfway_is_told_looked_after_and_can_be_lifted()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.Block.FailsHalfway = true;

        var said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));

        Assert.Equal([State(TunnelState.Off, BlockState.Damaged), new HelperEvent.Failed(HelperProblem.BlockNotConfirmed, "The block does not stand: Windows takes no route.")], said);
        Assert.Null(lab.Computer.Core);

        lab.Computer.Block.FailsHalfway = false;
        Assert.Equal([State(TunnelState.Off)], await LookAsync(lab, happened => happened is HelperEvent.StateChanged));

        await lab.AskAsync(new HelperCommand.ReleaseBlock());
        Assert.Null(lab.Computer.Block.Standing);
    }

    [Fact]
    public async Task A_block_that_nobody_can_read_back_is_told_and_can_be_lifted()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.Block.FallsSilent = true;

        var said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));

        Assert.Equal(State(TunnelState.Off, BlockState.Damaged), said[0]);
        Assert.Equal(HelperProblem.BlockNotConfirmed, Assert.IsType<HelperEvent.Failed>(said[^1]).Problem);

        lab.Computer.Block.CannotBeRead = false;
        await lab.AskAsync(new HelperCommand.ReleaseBlock());
        Assert.Null(lab.Computer.Block.Standing);
    }

    /// <summary>It can be there all the same. Whoever calls it gone takes the button away that lifts it.</summary>
    [Fact]
    public async Task A_block_that_cannot_be_read_at_the_start_is_neither_called_gone_nor_lifted()
    {
        var computer = new FakeComputer { Block = { CannotBeRead = true, Standing = new BlockRequest("box", 7, AllowLocalNetwork: true, Only: null) } };
        await using var lab = new HelperLab { Computer = computer };

        var welcome = await lab.WelcomeAsync();
        await lab.AskAsync(new HelperCommand.TorReady(false));

        Assert.Equal(BlockState.Damaged, welcome.State.Blocking);
        Assert.True(welcome.Found.Block);
        Assert.DoesNotContain("remove the block", computer.Calls.All);

        computer.Block.CannotBeRead = false;
        Assert.Equal([State(TunnelState.Off)], await LookAsync(lab, happened => happened is HelperEvent.StateChanged));
        await lab.AskAsync(new HelperCommand.ReleaseBlock());
        Assert.Null(computer.Block.Standing);
    }

    /// <summary>"On" is only what Windows has just confirmed.</summary>
    [Fact]
    public async Task A_block_that_cannot_be_read_any_more_is_not_called_on()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        lab.Computer.Block.CannotBeRead = true;

        Assert.Equal([State(TunnelState.Running, BlockState.Damaged)], await LookAsync(lab, happened => happened is HelperEvent.StateChanged));

        lab.Computer.Block.CannotBeRead = false;
        Assert.Equal([State(TunnelState.Running)], await LookAsync(lab, happened => happened is HelperEvent.StateChanged));
    }

    public static TheoryData<string> Ends => ["app", "tunnel for good", "failed start", "new plan refused", "canceled start", "quit", "stop that keeps it"];

    /// <summary>Only the user lifts it: nothing that ends or fails does, in whatever order (3.8.3).</summary>
    [Theory]
    [MemberData(nameof(Ends))]
    public async Task Nothing_that_ends_takes_the_block_away(string end)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        var before = lab.Computer.Calls.All.Length;

        await EndAsync(lab, end);

        // Also not for a moment.
        Assert.NotNull(lab.Computer.Block.Standing);
        Assert.DoesNotContain("remove the block", lab.Computer.Calls.All[before..]);
    }

    private static async Task EndAsync(HelperLab lab, string end)
    {
        switch (end)
        {
            case "app":
                await lab.EndAppAsync();
                break;
            case "tunnel for good":
                lab.Computer.RefusesEveryStart = true;
                lab.Computer.Core!.End(1);
                await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged { State: { Tunnel: TunnelState.Off, Blocking: BlockState.On } });
                break;
            case "failed start":
                lab.Computer.RefusesEveryStart = true;
                Assert.IsType<HelperEvent.Failed>((await lab.AskAsync(StartBlocked(HelperLab.Plan())))[^1]);
                break;
            case "new plan refused":
                Assert.IsType<HelperEvent.Failed>((await lab.AskAsync(StartBlocked(HelperLab.Plan() with { EnginePaths = [] })))[^1]);
                break;
            case "canceled start":
                lab.Computer.NamesComeFromTunnel = false;
                await lab.SendAsync(StartBlocked(HelperLab.Plan()));
                await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged { State.Tunnel: TunnelState.Starting });
                await lab.SendAsync(new HelperCommand.StopTunnel(KeepBlock: true));
                Assert.IsType<HelperEvent.Failed>((await lab.AnswerAsync())[^1]);
                Assert.Equal(Done, (await lab.AnswerAsync())[^1]);
                break;
            case "quit":
                await lab.AskAsync(new HelperCommand.Quit());
                await lab.WaitForEndAsync();
                break;
            default:
                Assert.Equal([State(TunnelState.Off), Done], await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: true)));
                break;
        }
    }

    public static TheoryData<string> Wishes => ["stop", "release", "repair"];

    [Theory]
    [MemberData(nameof(Wishes))]
    public async Task The_user_lifts_it(string wish)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();

        var said = await lab.AskAsync(wish switch
        {
            "stop" => new HelperCommand.StopTunnel(KeepBlock: false),
            "release" => new HelperCommand.ReleaseBlock(),
            _ => new HelperCommand.Repair(OfOldVersion: false),
        });

        Assert.Equal(Done, said[^1]);
        Assert.Contains(said, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.Off });
        Assert.Null(lab.Computer.Block.Standing);
    }

    /// <summary>systemd tells app and helper at the same time. The helper went at once, and the computer stayed offline.</summary>
    [Fact]
    public async Task The_user_lifts_it_too_by_stopping_the_service()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();

        lab.TellToEnd();
        var said = await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: false));

        Assert.Equal(Done, said[^1]);
        Assert.Null(lab.Computer.Block.Standing);
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task A_helper_that_is_told_to_end_does_not_wait_for_ever_for_its_app()
    {
        await using var lab = new HelperLab { TimeRuns = true };
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();

        lab.TellToEnd();
        await lab.WaitForEndAsync();

        Assert.NotNull(lab.Computer.Block.Standing);
        lab.NothingIsLeft();
    }

    [Theory]
    [MemberData(nameof(Wishes))]
    public async Task A_block_that_stays_is_no_success(string wish)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        lab.Computer.Block.KeepsEverything = true;

        var said = await lab.AskAsync(wish switch
        {
            "stop" => new HelperCommand.StopTunnel(KeepBlock: false),
            "release" => new HelperCommand.ReleaseBlock(),
            _ => new HelperCommand.Repair(OfOldVersion: false),
        });

        Assert.Equal(new HelperEvent.Failed(HelperProblem.BlockNotReleased, "The filters are held by another program."), said[^1]);
        Assert.DoesNotContain(said, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.Off });
    }

    /// <summary>3.8.3: after a crash nobody told the user why there was no internet.</summary>
    [Fact]
    public async Task The_next_helper_finds_the_block_and_leaves_it_to_the_user()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        await lab.EndAppAsync();

        await using var next = new HelperLab { Root = lab.Root, Computer = lab.Computer };
        var welcome = await next.WelcomeAsync();

        Assert.Equal(new HelperState(TunnelState.Off, BlockState.On, BlocksOnlyApps: false, TorOnly: TorOnlyState.Off), welcome.State);
        Assert.True(welcome.Found.Block);
        Assert.NotNull(lab.Computer.Block.Standing);

        await next.AskAsync(new HelperCommand.ReleaseBlock());
        Assert.Null(lab.Computer.Block.Standing);
    }

    /// <summary>Another user is signed in too, and his block is not ours to lift.</summary>
    [Fact]
    public async Task The_block_of_another_helper_is_left_alone()
    {
        await using var first = new HelperLab();
        await first.WelcomeAsync();
        await first.StartBlockedAsync();
        await using var second = new HelperLab { Root = first.Root, Computer = first.Computer, TimeRuns = true };

        var welcome = await second.WelcomeAsync();
        var release = await second.AskAsync(new HelperCommand.ReleaseBlock());
        await second.CloseAsync();

        Assert.Equal(BlockState.On, welcome.State.Blocking);
        Assert.False(welcome.Found.Block);
        Assert.Equal(HelperProblem.BlockNotReleased, Assert.IsType<HelperEvent.Failed>(release[^1]).Problem);
        Assert.NotNull(first.Computer.Block.Standing);
    }

    /// <summary>What the other one has lifted by now is no block any more.</summary>
    [Fact]
    public async Task The_end_of_the_block_of_another_helper_is_told_too()
    {
        await using var first = new HelperLab();
        await first.WelcomeAsync();
        await first.StartBlockedAsync();
        await using var second = new HelperLab { Root = first.Root, Computer = first.Computer, TimeRuns = true };
        await second.WelcomeAsync();

        await first.AskAsync(new HelperCommand.ReleaseBlock());

        Assert.Equal([State(TunnelState.Off, BlockState.Off)], await LookAsync(second, happened => happened is HelperEvent.StateChanged));
    }

    /// <summary>Else the block would keep the next tunnel away from Tor, and nobody would mend it.</summary>
    [Fact]
    public async Task The_block_of_another_helper_that_has_ended_is_looked_after_by_the_next_tunnel()
    {
        await using var first = new HelperLab();
        await first.WelcomeAsync();
        await first.StartBlockedAsync();
        await using var second = new HelperLab { Root = first.Root, Computer = first.Computer, TimeRuns = true };
        await second.WelcomeAsync();
        await first.EndAppAsync();
        first.Computer.Block.Standing = first.Computer.Block.Standing! with { Adapter = 5 };

        await second.StartAsync();
        Assert.Equal(FakeBlock.Adapter, first.Computer.Block.Standing.Adapter);

        first.Computer.Block.Missing = "A filter is missing.";
        await LookAsync(second, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.On });
        Assert.Null(first.Computer.Block.Missing);
    }

    [Fact]
    public async Task A_damaged_block_is_told_and_mended()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        lab.Computer.Block.Missing = "A filter is missing.";

        var said = await LookAsync(lab, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.On });

        Assert.Equal([State(TunnelState.Running, BlockState.Damaged), State(TunnelState.Running)], said);
        Assert.Null(lab.Computer.Block.Missing);
    }

    /// <summary>Somebody has taken all of it away, for example with the tools of Windows.</summary>
    [Fact]
    public async Task A_block_that_is_gone_comes_back()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        lab.Computer.Block.Standing = null;

        await LookAsync(lab, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.On });

        Assert.Equal(lab.Computer.Block.Requests[^2], lab.Computer.Block.Standing);
    }

    /// <summary>As long as it cannot be mended nobody may call it on.</summary>
    [Fact]
    public async Task A_block_that_stays_damaged_is_tried_again_and_again()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        (lab.Computer.Block.Missing, lab.Computer.Block.TakesNothing) = ("A filter is missing.", true);

        var said = await LookAsync(lab, happened => happened is HelperEvent.LogLine { Text: "The block could not be mended: The service of the filters does not run." });
        Assert.Equal([State(TunnelState.Running, BlockState.Damaged)], said);

        lab.Computer.Block.TakesNothing = false;
        Assert.Equal([State(TunnelState.Running)], await LookAsync(lab, happened => happened is HelperEvent.StateChanged));
    }

    [Fact]
    public async Task A_damaged_block_of_an_earlier_helper_is_mended_too()
    {
        var computer = new FakeComputer();
        var left = new BlockRequest("box", 7, AllowLocalNetwork: true, Only: null);
        (computer.Block.Standing, computer.Block.Missing) = (left, "A filter is missing.");
        await using var lab = new HelperLab { Computer = computer };

        var welcome = await lab.WelcomeAsync();
        var next = await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged);

        Assert.Equal(BlockState.Damaged, welcome.State.Blocking);
        Assert.Equal([State(TunnelState.Off)], next);
        Assert.Equal(left, Assert.Single(computer.Block.Requests));
    }

    /// <summary>Lists of 3.x hold only names, and a program of that name can be started at any time.</summary>
    [Fact]
    public async Task A_chosen_program_that_starts_later_is_added_and_stays()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync(SomeApps(new AppRoute(new(MatchKind.Name, "chat"), TrafficPath.Tor, null)));
        Assert.Empty(lab.Computer.Block.Standing!.Only!.Programs);

        lab.Computer.Programs.Runs.Add("/opt/chat");
        lab.PassTheTimeBetweenLooks();
        await Patience.UntilAsync(() => lab.Computer.Block.Standing!.Only!.Programs.Length == 1);

        lab.Computer.Programs.Runs.Clear();
        lab.Computer.Block.Missing = "A filter is missing.";
        await LookAsync(lab, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.On });
        Assert.Single(lab.Computer.Block.Standing!.Only!.Programs);
    }

    /// <summary>Until the tunnel is back it would be outside, and nobody looks meanwhile.</summary>
    [Fact]
    public async Task A_chosen_program_that_has_just_started_is_closed_in_before_a_tunnel_that_ended_comes_back()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync(SomeApps(new AppRoute(new(MatchKind.Name, "chat"), TrafficPath.Tor, null)));
        var closed = new List<string[]>();
        lab.Computer.WhenStarted = () =>
        {
            closed.Add(lab.Computer.Block.Standing!.Only!.Programs);
            lab.Computer.Programs.Runs.Add("/opt/other/chat");
        };

        lab.Computer.Programs.Runs.Add("/opt/chat");
        lab.Computer.Core!.End(1);
        await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged { State: { Tunnel: TunnelState.Running, Blocking: BlockState.On } });

        Assert.Single(Assert.Single(closed));
        Assert.Equal(2, lab.Computer.Block.Standing!.Only!.Programs.Length);
    }

    /// <summary>What closes the whole computer stays like that until somebody gets another block.</summary>
    [Fact]
    public async Task A_refused_change_to_some_apps_opens_nothing_for_the_others()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartBlockedAsync();
        lab.Computer.Block.TakesNothing = true;
        Assert.IsType<HelperEvent.Failed>((await lab.AskAsync(StartBlocked(SomeApps(new AppRoute(new(MatchKind.Name, "chat"), TrafficPath.Tor, null)))))[^1]);
        (lab.Computer.Block.TakesNothing, lab.Computer.Block.Missing) = (false, "A filter is missing.");

        await LookAsync(lab, happened => happened is HelperEvent.StateChanged { State.Blocking: BlockState.On });

        Assert.Null(lab.Computer.Block.Standing!.Only);
    }

    /// <summary>The block comes first, so nothing is outside while the old tunnel program makes room for the new one.</summary>
    [Fact]
    public async Task A_tunnel_goes_on_if_the_block_of_the_next_one_does_not_stand()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();
        var core = lab.Computer.Core!;
        lab.Computer.Block.TakesNothing = true;

        var said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));

        Assert.Equal(HelperProblem.BlockNotConfirmed, Assert.IsType<HelperEvent.Failed>(Assert.Single(said)).Problem);
        Assert.False(core.WasKilled);
        Assert.Same(core, lab.Computer.Core);
    }

    [Fact]
    public async Task The_app_hears_that_only_some_programs_are_blocked()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        var said = await lab.AskAsync(StartBlocked(TunnelCases.SomeApps(lab.Computer.System)));

        Assert.All(said.OfType<HelperEvent.StateChanged>(), happened => Assert.True(happened.State.BlocksOnlyApps));
        said = await lab.AskAsync(StartBlocked(HelperLab.Plan()));
        Assert.All(said.OfType<HelperEvent.StateChanged>(), happened => Assert.False(happened.State.BlocksOnlyApps));
    }

    /// <summary>Virtual machines do not pass the filters. It is noted, because the rule for them stays when the helper is ended.</summary>
    [Fact]
    public async Task With_a_closed_home_network_machines_do_not_reach_it_either()
    {
        await using var lab = new HelperLab { Computer = { Block = { HasMachines = true } } };
        await lab.WelcomeAsync();
        var closed = HelperLab.Plan() with { AllowLocalNetwork = false };

        await lab.StartBlockedAsync(closed);
        Assert.True(lab.Computer.Block.IsHomeOfMachinesClosed);
        Assert.Contains("close the home of machines, journal: Files HomeOfMachines end", lab.Computer.Calls.All);

        await lab.AskAsync(new HelperCommand.StopTunnel(KeepBlock: true));
        Assert.True(lab.Computer.Block.IsHomeOfMachinesClosed);

        await lab.AskAsync(new HelperCommand.ReleaseBlock());
        Assert.False(lab.Computer.Block.IsHomeOfMachinesClosed);
        lab.NothingIsLeft();

        await lab.StartBlockedAsync(closed);
        await lab.StartBlockedAsync();
        Assert.False(lab.Computer.Block.IsHomeOfMachinesClosed);

        // A machine is no chosen program, so it goes on like all the others.
        await lab.StartBlockedAsync(SomeApps() with { AllowLocalNetwork = false });
        Assert.False(lab.Computer.Block.IsHomeOfMachinesClosed);
    }

    [Fact]
    public async Task Without_machines_nothing_is_noted_for_them()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        await lab.StartBlockedAsync(HelperLab.Plan() with { AllowLocalNetwork = false });

        Assert.DoesNotContain("HomeOfMachines", await File.ReadAllTextAsync(lab.Journal, Cancel));
    }

    /// <summary>The filters go with a restart of the computer, and the rest must not outlive them.</summary>
    [Fact]
    public async Task What_is_left_of_a_block_without_the_block_is_cleared_away()
    {
        await using var lab = new HelperLab { Computer = { Block = { HasMachines = true, IsHomeOfMachinesClosed = true } } };
        Directory.CreateDirectory(lab.Data);
        await File.WriteAllTextAsync(lab.Journal, "HomeOfMachines\nend", Cancel);

        var welcome = await lab.WelcomeAsync();
        await lab.AskAsync(new HelperCommand.TorReady(false));

        Assert.Equal(new Leftovers(false, false), welcome.Found);
        Assert.False(lab.Computer.Block.IsHomeOfMachinesClosed);
        Assert.Contains("remove the block", lab.Computer.Calls.All);
        lab.NothingIsLeft();
    }

    private static HelperCommand.StartTunnel StartBlocked(RoutingPlan plan) => new(plan, Block: true);

    private static RoutingPlan SomeApps(params AppRoute[] apps) => TunnelCases.SomeApps(new FakeComputer().System) with { Apps = [.. apps] };

    private static HelperEvent.StateChanged State(TunnelState tunnel, BlockState blocking = BlockState.On) => new(new HelperState(tunnel, blocking, BlocksOnlyApps: false, TorOnly: TorOnlyState.Off));

    private static async Task<IReadOnlyList<HelperEvent>> LookAsync(HelperLab lab, Predicate<HelperEvent> last)
    {
        lab.PassTheTimeBetweenLooks();
        return await lab.HearUntilAsync(last);
    }

    /// <summary>Without what the journal said at that moment.</summary>
    private static IEnumerable<string> Steps(HelperLab lab) => lab.Computer.Calls.All.Select(call => call.Split(", journal")[0]);
}
