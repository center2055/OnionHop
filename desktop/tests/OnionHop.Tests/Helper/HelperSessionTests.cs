using OnionHop.Tunnel;

namespace OnionHop.Tests.Helper;

/// <summary>The talk between app and helper, without what a tunnel does by itself.</summary>
public sealed class HelperSessionTests
{
    private static readonly HelperCommand Stop = new HelperCommand.StopTunnel(KeepBlock: false);

    /// <summary>The app believes only the helper that knows its code.</summary>
    [Fact]
    public async Task Hello_is_answered_with_the_code_of_the_start_line()
    {
        await using var lab = new HelperLab();

        var welcome = await lab.WelcomeAsync();

        Assert.Equal(HelperLab.Code, welcome.Code);
        Assert.Equal(HelperConnection.Protocol, welcome.Protocol);
        Assert.Equal(new HelperState(TunnelState.Off, BlockState.Off, TorOnly: false), welcome.State);
        Assert.Equal(new Leftovers(Tunnel: false, Block: false, Dns: false, OldVersion: false), welcome.Found);
    }

    [Fact]
    public async Task An_app_of_another_version_hears_why_and_the_helper_ends()
    {
        await using var lab = new HelperLab();
        await lab.ConnectAsync();

        var answer = await lab.AskAsync(new HelperCommand.Hello(HelperConnection.Protocol + 1));

        Assert.Equal(HelperProblem.OtherProtocol, Assert.IsType<HelperEvent.Failed>(Assert.Single(answer)).Problem);
        await lab.WaitForEndAsync();
    }

    [Fact]
    public async Task Whoever_does_not_begin_with_Hello_gets_nothing()
    {
        await using var lab = new HelperLab();
        await lab.ConnectAsync();

        await lab.SendAsync(new HelperCommand.StartTunnel(HelperLab.Plan(), Block: false));

        await lab.WaitForEndAsync();
        Assert.Empty(lab.Computer.Calls.All);
    }

    [Fact]
    public async Task Every_command_gets_one_answer()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(Stop));
        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(new HelperCommand.ReleaseBlock()));
        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(new HelperCommand.TorReady(true)));
        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(new HelperCommand.Repair()));
        Assert.Equal([new HelperEvent.Done()], await lab.AskAsync(new HelperCommand.Quit()));
        await lab.WaitForEndAsync();
    }

    /// <summary>Until step 19. A tunnel without the block that was asked for would be a false promise.</summary>
    [Fact]
    public async Task Block_and_Tor_only_mode_are_refused_for_now()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();

        var block = await lab.AskAsync(new HelperCommand.StartTunnel(HelperLab.Plan(), Block: true));
        var torOnly = await lab.AskAsync(new HelperCommand.SetTorOnly(true, [@"C:\Tor\tor.exe"]));

        Assert.Equal(HelperProblem.BlockNotConfirmed, Assert.IsType<HelperEvent.Failed>(Assert.Single(block)).Problem);
        Assert.Equal(HelperProblem.TorOnlyRefused, Assert.IsType<HelperEvent.Failed>(Assert.Single(torOnly)).Problem);
        Assert.Null(lab.Computer.Core);
    }

    [Fact]
    public async Task A_plan_outside_the_limits_changes_nothing()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        var wrong = HelperLab.Plan() with { EnginePaths = ["tor.exe"] };

        var answer = await lab.AskAsync(new HelperCommand.StartTunnel(wrong, Block: false));

        Assert.Equal(new HelperEvent.Failed(HelperProblem.PlanRefused, "The plan is refused: EnginePath."), Assert.Single(answer));
        Assert.Null(lab.Computer.Core);
        Assert.False(Directory.Exists(lab.Core));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_its_app_the_helper_undoes_everything_and_ends(bool closesPipe)
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync("geoip-xx");

        if (closesPipe) await lab.CloseAsync();
        else await lab.EndAppAsync();

        Assert.True(lab.Computer.Core!.WasKilled);
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task Without_its_app_a_start_in_the_middle_is_undone_too()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.NamesComeFromTunnel = false;
        await lab.SendAsync(new HelperCommand.StartTunnel(HelperLab.Plan(), Block: false));
        await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged);

        await lab.CloseAsync();

        lab.NothingIsLeft();
    }

    /// <summary>Whoever has canceled should not wait until the start has failed by itself, and a late success must not stay.</summary>
    [Fact]
    public async Task A_stop_ends_a_start_that_is_not_done()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        lab.Computer.NamesComeFromTunnel = false;
        await lab.SendAsync(new HelperCommand.StartTunnel(HelperLab.Plan(), Block: false));
        await lab.HearUntilAsync(happened => happened is HelperEvent.StateChanged);

        await lab.SendAsync(Stop);

        Assert.Equal(HelperProblem.TunnelDidNotStart, Assert.IsType<HelperEvent.Failed>((await lab.AnswerAsync())[^1]).Problem);
        Assert.Equal([new HelperEvent.Done()], await lab.AnswerAsync());
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task Quit_undoes_everything_before_the_answer()
    {
        await using var lab = new HelperLab();
        await lab.WelcomeAsync();
        await lab.StartAsync();

        var answer = await lab.AskAsync(new HelperCommand.Quit());

        Assert.IsType<HelperEvent.Done>(answer[^1]);
        lab.NothingIsLeft();
        await lab.WaitForEndAsync();
    }

    /// <summary>The app, the command line and a portable version never take each other's helper, and two users can be signed in.</summary>
    [Fact]
    public async Task A_second_helper_leaves_the_tunnel_of_the_first_one_alone()
    {
        await using var first = new HelperLab();
        await first.WelcomeAsync();
        await first.StartAsync();
        await using var second = new HelperLab { Root = first.Root, Computer = first.Computer, TimeRuns = true };

        var welcome = await second.WelcomeAsync();
        var start = await second.AskAsync(new HelperCommand.StartTunnel(HelperLab.Plan(), Block: false));
        var repair = await second.AskAsync(new HelperCommand.Repair());
        var stop = await second.AskAsync(Stop);
        await second.CloseAsync();

        Assert.False(welcome.Found.Tunnel);
        Assert.Equal("Another OnionHop on this computer has a tunnel.", Assert.IsType<HelperEvent.Failed>(Assert.Single(start)).Detail);
        Assert.IsType<HelperEvent.Failed>(Assert.Single(repair));
        Assert.IsType<HelperEvent.Done>(Assert.Single(stop));
        Assert.False(first.Computer.Core!.WasKilled);
        Assert.True(first.Computer.Rules);
    }

    /// <summary>Between the Hello and the start the other one was ended by force, after a note and before the change itself.</summary>
    [Fact]
    public async Task What_the_other_helper_has_left_since_the_Hello_is_undone_before_a_start()
    {
        await using var first = new HelperLab();
        await first.WelcomeAsync();
        await using var second = new HelperLab { Root = first.Root, Computer = first.Computer, TimeRuns = true };
        await second.WelcomeAsync();
        await first.CloseAsync();
        await File.WriteAllTextAsync(second.Journal, "Files\nTunnelProgram\nFirewallRules\nend", TestContext.Current.CancellationToken);

        await second.StartAsync();

        Assert.True(second.Computer.Rules);
        Assert.Single(second.TunnelFolders);
    }

    [Fact]
    public async Task A_helper_waits_for_one_that_is_just_ending()
    {
        await using var first = new HelperLab();
        await first.WelcomeAsync();
        await using var second = new HelperLab { Root = first.Root, Computer = first.Computer };
        await second.ConnectAsync();
        await second.SendAsync(new HelperCommand.Hello(HelperConnection.Protocol));
        await first.CloseAsync();
        second.TimeRuns = true;

        Assert.IsType<HelperEvent.Welcome>(Assert.Single(await second.AnswerAsync()));

        second.TimeRuns = false;
        await second.StartAsync();
    }
}
