using System.IO.Pipes;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Helper;
using OnionHop.Platform;
using OnionHop.Tests.Helper;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

/// <summary>The app and the real helper together, over a real pipe. Only the computer behind the helper is a fake.</summary>
public sealed class TunnelHostTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tunnel_goes_up_and_down_and_the_app_hears_of_it()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        var heard = new List<TunnelState>();
        host.Happened += happened =>
        {
            if (happened is HelperEvent.StateChanged change) heard.Add(change.State.Tunnel);
        };

        Assert.Null(await host.AskPermissionAsync(Cancel));
        Assert.False(host.IsRunning);
        Assert.Null(await host.StartAsync(HelperLab.Plan("geoip-xx"), block: false, Cancel));
        Assert.True(host.IsRunning);
        Assert.Null(await host.TellTorReadyAsync(true));
        Assert.Null(await host.ReleaseBlockAsync());
        Assert.Null(await host.StopAsync(keepBlock: false));
        Assert.False(host.IsRunning);

        Assert.Equal([TunnelState.Starting, TunnelState.Running, TunnelState.Off], heard);
        Assert.Equal(["waiting", "ready"], lab.Computer.ToldAboutTor);
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task The_user_is_asked_once_for_each_helper()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab);
        await using var host = new TunnelHost(starter, lab.Clock);

        await Task.WhenAll(host.AskPermissionAsync(Cancel), host.AskPermissionAsync(Cancel));
        await host.AskPermissionAsync(Cancel);

        Assert.Equal(1, starter.Questions);
    }

    [Fact]
    public async Task A_no_of_the_user_is_the_reason_and_can_be_changed()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { Refusal = new Reason(ReasonCode.AdminDeclined) };
        await using var host = new TunnelHost(starter, lab.Clock);

        Assert.Equal(ReasonCode.AdminDeclined, (await host.AskPermissionAsync(Cancel))!.Code);
        Assert.Equal(ReasonCode.HelperDidNotStart, (await host.StartAsync(HelperLab.Plan(), block: false, Cancel))!.Code);
        Assert.Null(await host.StopAsync(keepBlock: false));

        starter.Refusal = null;
        Assert.Null(await host.AskPermissionAsync(Cancel));
    }

    /// <summary>
    /// The question stays on the screen when nobody in OnionHop waits for it any more, and it can be behind another window. A
    /// second one beside it would have to be answered as well.
    /// </summary>
    [Fact]
    public async Task Whoever_calls_a_question_off_and_asks_again_waits_for_the_same_one()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { UntilAnswered = new TaskCompletionSource() };
        await using var host = new TunnelHost(starter, lab.Clock);
        for (var i = 0; i < 2; i++) await AskAndCallOffAsync(host);

        var asking = host.AskPermissionAsync(Cancel);
        starter.UntilAnswered.SetResult();

        Assert.Null(await asking.InTimeAsync());
        Assert.Equal(1, starter.Questions);
        Assert.Null(await host.StartAsync(HelperLab.Plan(), block: false, Cancel));
    }

    /// <summary>A program with all rights that nobody needs must not stay.</summary>
    [Fact]
    public async Task A_yes_to_a_question_that_was_called_off_leaves_no_helper()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { UntilAnswered = new TaskCompletionSource() };
        await using var host = new TunnelHost(starter, lab.Clock);
        await AskAndCallOffAsync(host);

        starter.UntilAnswered.SetResult();
        await starter.Last!.InTimeAsync();
        await lab.WaitForEndAsync();

        await using var next = new HelperLab();
        starter.Lab = next;
        Assert.Null(await host.AskPermissionAsync(Cancel));
        Assert.Equal(2, starter.Questions);
        await host.DisposeAsync();
    }

    [Fact]
    public async Task After_a_no_to_a_question_that_was_called_off_the_user_is_asked_again()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { UntilAnswered = new TaskCompletionSource(), Refusal = new Reason(ReasonCode.AdminDeclined) };
        await using var host = new TunnelHost(starter, lab.Clock);
        await AskAndCallOffAsync(host);
        starter.UntilAnswered.SetResult();
        await Assert.ThrowsAsync<ReasonException>(() => starter.Last!.InTimeAsync());

        starter.Refusal = null;
        Assert.Null(await host.AskPermissionAsync(Cancel));
        Assert.Equal(2, starter.Questions);
    }

    [Fact]
    public async Task The_end_of_the_app_ends_the_wait_for_a_question_that_was_called_off()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { UntilAnswered = new TaskCompletionSource() };
        var host = new TunnelHost(starter, lab.Clock);
        await AskAndCallOffAsync(host);

        await host.DisposeAsync();

        Assert.True(starter.Last!.IsCanceled);
    }

    /// <summary>Only an administrator can lift it, so nobody may say that it is gone.</summary>
    [Fact]
    public async Task Without_a_helper_a_block_stays()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { Seen = HelperTraces.None with { IsBlocked = true } };
        await using var host = new TunnelHost(starter, lab.Clock);
        Assert.Equal(ReasonCode.BlockNotReleased, (await host.ReleaseBlockAsync())?.Code);
        starter.Seen = HelperTraces.None;
        Assert.Null(await host.ReleaseBlockAsync());

        await host.AskPermissionAsync(Cancel);
        await host.StartAsync(HelperLab.Plan(), block: true, Cancel);
        Assert.Null(await host.ReleaseBlockAsync());
        Assert.Null(lab.Computer.Block.Standing);

        var lost = new TaskCompletionSource();
        host.Lost += _ => lost.TrySetResult();
        await lab.EndAppAsync();
        await lost.Task.InTimeAsync();
        starter.Seen = HelperTraces.None with { IsBlocked = true };
        Assert.Equal(ReasonCode.BlockNotReleased, (await host.ReleaseBlockAsync())?.Code);
    }

    [Fact]
    public async Task Tor_only_mode_is_switched_by_a_helper_and_the_user_is_asked_for_it() // (#94)
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab) { Refusal = new Reason(ReasonCode.AdminDeclined) };
        await using var host = new TunnelHost(starter, lab.Clock);
        var tor = Path.GetFullPath("/OnionHop/tor.exe");
        Assert.Equal(ReasonCode.AdminDeclined, (await host.SetTorOnlyAsync(true, [tor], Cancel))?.Code);

        starter.Refusal = null;
        Assert.Null(await host.SetTorOnlyAsync(true, [tor], Cancel));
        Assert.Contains(tor, lab.Computer.Firewall.OfMode);
        lab.Computer.Firewall.Fails = "open";
        Assert.Equal(ReasonCode.NotUndone, (await host.SetTorOnlyAsync(false, [], Cancel))?.Code);
    }

    /// <summary>The rules of a tunnel that stands are no leftovers. What is there after its helper has ended is.</summary>
    [Fact]
    public async Task While_a_helper_is_there_nothing_is_called_left_behind()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab) { Seen = new HelperTraces(true, true, false, TorOnlyState.On) }, lab.Clock);
        var lost = new TaskCompletionSource();
        host.Lost += _ => lost.TrySetResult();
        Assert.Equal(new HelperTraces(true, true, false, TorOnlyState.On), host.Look());

        await host.AskPermissionAsync(Cancel);
        Assert.Equal(new HelperTraces(false, false, false, TorOnlyState.On), host.Look());

        await lab.EndAppAsync();
        await lost.Task.InTimeAsync();
        Assert.True(host.Look().NeedsRepair);
    }

    /// <summary>Another program of the user could connect to the pipe first.</summary>
    [Fact]
    public async Task Whoever_does_not_know_the_code_is_not_the_helper()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab) { Code = "a guess" }, lab.Clock);

        Assert.Equal(ReasonCode.HelperDidNotStart, (await host.AskPermissionAsync(Cancel))!.Code);

        await lab.WaitForEndAsync();
    }

    /// <summary>Until it has shown the code it could be any program, and the window must not believe that a tunnel stands.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nothing_is_believed_before_the_code_was_right(bool greetsFirst)
    {
        var (ours, theirs) = await PipeAsync();
        using var stranger = new HelperConnection(theirs);
        var end = new TaskCompletionSource<string>();
        await using var talk = new HelperTalk(new HelperConnection(ours), "c3D4", _ => end.TrySetResult("believed"), _ => end.TrySetResult("over"));
        talk.Begin();
        var state = new HelperState(TunnelState.Running, BlockState.Off, BlocksOnlyApps: false, TorOnly: TorOnlyState.Off);
        if (greetsFirst)
        {
            var asking = talk.AskAsync(new HelperCommand.Hello(HelperConnection.Protocol));
            await stranger.ReadCommandAsync(Cancel);
            await stranger.SendAsync(new HelperEvent.Welcome(HelperConnection.Protocol, "a guess", state, new Leftovers(false, false, false, false)), Cancel);
            await asking.InTimeAsync();
        }

        await stranger.SendAsync(new HelperEvent.StateChanged(state), Cancel);

        Assert.Equal("over", await end.Task.InTimeAsync());
    }

    /// <summary>The pipe takes no such message, and the answers to all later commands would be mixed up.</summary>
    [Fact]
    public async Task A_plan_that_is_too_large_for_the_pipe_is_refused_and_the_talk_goes_on()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        await host.AskPermissionAsync(Cancel);
        var list = new SiteList("geoip-xx", new byte[SiteList.MaxBytes]);
        var plan = HelperLab.Plan() with { Sites = [new(SiteKind.Country, "xx", TrafficPath.Direct, [.. Enumerable.Repeat(list, 17)])] };

        var refused = await host.StartAsync(plan, block: false, Cancel);

        Assert.Equal(new Reason(ReasonCode.Internal, "The plan is refused: SiteListTooLarge."), refused);
        Assert.Null(await host.StartAsync(HelperLab.Plan(), block: false, Cancel).InTimeAsync());
    }

    /// <summary>A mistake in the window must not become a connect that waits forever.</summary>
    [Fact]
    public async Task Whoever_waits_gets_an_answer_also_when_a_listener_fails()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        host.Happened += _ => throw new InvalidOperationException("A mistake in the window.");
        await host.AskPermissionAsync(Cancel);

        var answer = await host.StartAsync(HelperLab.Plan(), block: false, Cancel).InTimeAsync();

        Assert.Equal(ReasonCode.TunnelStopped, answer!.Code);
        await Assert.ThrowsAsync<InvalidOperationException>(() => host.DisposeAsync().AsTask());
    }

    /// <summary>The helper hangs and reads nothing. That is its end and no cancel of the user.</summary>
    [Fact]
    public async Task A_command_that_nobody_reads_ends_with_the_pipe()
    {
        var (ours, theirs) = await PipeAsync();
        await using var silent = theirs;
        var talk = new HelperTalk(new HelperConnection(ours), "c3D4", _ => { }, _ => { });
        talk.Begin();
        var asking = talk.AskAsync(new HelperCommand.ReleaseBlock());

        await talk.DisposeAsync();

        Assert.Null(await asking.InTimeAsync());
    }

    [Fact]
    public async Task A_helper_that_connects_and_says_nothing_is_too_slow()
    {
        await using var lab = new HelperLab();
        var (ours, theirs) = await PipeAsync();
        await using var silent = theirs;
        await using var host = new TunnelHost(new Starter(lab) { Instead = ours }, lab.Clock);

        Assert.Equal(ReasonCode.HelperTooSlow, (await lab.Clock.RunUntilAsync(host.AskPermissionAsync(Cancel)))!.Code);
    }

    /// <summary>A helper that brings its program back answers nothing meanwhile. Taken for one that hangs, it would be ended.</summary>
    [Fact]
    public async Task The_app_waits_longer_for_an_answer_than_a_restart_can_take()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        var startsAgain = new TaskCompletionSource();
        await host.AskPermissionAsync(Cancel);
        Assert.Null(await host.StartAsync(HelperLab.Plan(), block: false, Cancel));
        host.Lost += reason => Assert.Fail(reason.ToString());
        host.Happened += happened =>
        {
            if (happened is HelperEvent.StateChanged { State.Tunnel: TunnelState.Starting }) startsAgain.TrySetResult();
        };
        lab.Computer.SaysThatItRuns = false;
        lab.Computer.Core!.End(7);
        await startsAgain.Task.InTimeAsync();

        Assert.Null(await lab.Clock.RunUntilAsync(host.TellTorReadyAsync(ready: false), secondsPerStep: 1));

        Assert.InRange(TunnelHost.CommandLimit, TunnelRunner.RestartLimit + TimeSpan.FromSeconds(30), TunnelHost.StartLimit);
    }

    /// <summary>3.13 heard "stop" too late, and the tunnel of a canceled connect stayed. Whether the block goes too is for the caller to say.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_canceled_start_leaves_no_tunnel_and_lifts_no_block(bool block)
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        await host.AskPermissionAsync(Cancel);
        lab.Computer.NamesComeFromTunnel = false;
        using var cancel = new CancellationTokenSource();
        host.Happened += happened =>
        {
            if (happened is HelperEvent.LogLine) cancel.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.StartAsync(HelperLab.Plan(), block, cancel.Token).InTimeAsync());

        lab.NothingIsLeft();
        Assert.Equal(block, lab.Computer.Block.Standing is not null);
        lab.Computer.NamesComeFromTunnel = true;
        Assert.Null(await host.StartAsync(HelperLab.Plan(), block: false, Cancel));
    }

    [Fact]
    public async Task Whoever_waits_for_a_helper_that_is_gone_gets_an_answer()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        await host.AskPermissionAsync(Cancel);
        lab.Computer.NamesComeFromTunnel = false;
        var starts = new TaskCompletionSource();
        host.Happened += happened =>
        {
            if (happened is HelperEvent.LogLine) starts.TrySetResult();
        };
        var starting = host.StartAsync(HelperLab.Plan(), block: false, Cancel);
        await starts.Task.InTimeAsync();

        await lab.EndAppAsync();

        Assert.Equal(ReasonCode.TunnelStopped, (await starting.InTimeAsync())!.Code);
    }

    /// <summary>A broken network without a word was the worst of it (3.13).</summary>
    [Fact]
    public async Task A_helper_that_is_gone_is_reported_and_the_next_one_can_repair()
    {
        await using var lab = new HelperLab();
        var starter = new Starter(lab);
        await using var host = new TunnelHost(starter, lab.Clock);
        var lost = new TaskCompletionSource<Reason>();
        host.Lost += lost.SetResult;
        await host.AskPermissionAsync(Cancel);

        await lab.EndAppAsync();

        Assert.Equal(ReasonCode.TunnelStopped, (await lost.Task.InTimeAsync()).Code);
        Assert.Equal(ReasonCode.TunnelStopped, (await host.StartAsync(HelperLab.Plan(), block: false, Cancel))!.Code);

        await using var next = new HelperLab { Computer = lab.Computer };
        lab.Computer.Rules = lab.Computer.Adapter = true;
        starter.Lab = next;
        Assert.Null(await host.RepairAsync(Cancel));
        Assert.Equal(2, starter.Questions);
        next.NothingIsLeft();
        await host.DisposeAsync();
    }

    /// <summary>Nobody has said that the tunnel is gone. What believes that it runs would keep a warning of Tor out of the log.</summary>
    [Fact]
    public async Task The_tunnel_of_a_helper_that_is_gone_does_not_run_with_the_next_one()
    {
        await using var lab = new HelperLab();
        await using var next = new HelperLab();
        var starter = new Starter(lab);
        await using var host = new TunnelHost(starter, lab.Clock);
        var lost = new TaskCompletionSource();
        host.Lost += _ => lost.TrySetResult();
        await host.AskPermissionAsync(Cancel);
        await host.StartAsync(HelperLab.Plan(), block: false, Cancel);

        // Its pipe breaks without a last word.
        await (await starter.Last!).DisposeAsync();
        await lost.Task.InTimeAsync();

        starter.Lab = next;
        Assert.Null(await host.AskPermissionAsync(Cancel));

        Assert.False(host.IsRunning);
    }

    [Fact]
    public async Task The_end_of_the_app_is_the_end_of_the_helper_and_no_loss()
    {
        await using var lab = new HelperLab();
        var host = new TunnelHost(new Starter(lab), lab.Clock);
        host.Lost += reason => Assert.Fail(reason.ToString());
        await host.AskPermissionAsync(Cancel);
        await host.StartAsync(HelperLab.Plan(), block: false, Cancel);

        await host.DisposeAsync();

        await lab.WaitForEndAsync();
        lab.NothingIsLeft();
    }

    [Fact]
    public async Task A_refused_tunnel_program_has_its_own_reason()
    {
        await using var lab = new HelperLab();
        Directory.CreateDirectory(lab.Beside);
        await File.WriteAllTextAsync(Path.Combine(lab.Beside, "box"), "another program", Cancel);
        await using var host = new TunnelHost(new Starter(lab), lab.Clock);
        await host.AskPermissionAsync(Cancel);

        var reason = await host.StartAsync(HelperLab.Plan(), block: false, Cancel);

        Assert.Equal(new Reason(ReasonCode.EngineMissing, "CoreNotTrusted: box is not the file that belongs to this version."), reason);
    }

    [Fact]
    public void Every_problem_of_the_helper_has_a_reason() =>
        Assert.All(Enum.GetValues<HelperProblem>(), problem => Assert.StartsWith($"{problem}", HelperReasons.Of(new HelperEvent.Failed(problem, "x")).Detail, StringComparison.Ordinal));

    private static async Task AskAndCallOffAsync(TunnelHost host)
    {
        using var cancel = new CancellationTokenSource();
        var asking = host.AskPermissionAsync(cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking.InTimeAsync());
    }

    private static async Task<(Stream Ours, Stream Theirs)> PipeAsync()
    {
        var name = $"OnionHop-test-{Guid.NewGuid():N}";
        var ours = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var theirs = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(ours.WaitForConnectionAsync(Cancel), theirs.ConnectAsync(Cancel));
        return (ours, theirs);
    }

    private sealed class Starter(HelperLab lab) : IHelperStarter
    {
        public HelperLab Lab { get; set; } = lab;

        public Reason? Refusal { get; set; }

        /// <summary>Null: the one that it was given.</summary>
        public string? Code { get; init; }

        /// <summary>Something else that has connected.</summary>
        public Stream? Instead { get; init; }

        public int Questions { get; private set; }

        /// <summary>Null: the user answers at once.</summary>
        public TaskCompletionSource? UntilAnswered { get; init; }

        /// <summary>The answer to the last question.</summary>
        public Task<Stream>? Last { get; private set; }

        public HelperTraces Seen { get; set; } = HelperTraces.None;

        public HelperTraces Look() => Seen;

        public Task<Stream> StartAsync(string code, CancellationToken cancel)
        {
            Questions++;
            return Last = AnswerAsync(code, cancel);
        }

        private async Task<Stream> AnswerAsync(string code, CancellationToken cancel)
        {
            if (UntilAnswered is not null) await UntilAnswered.Task.WaitAsync(cancel);
            return Refusal is null ? Instead ?? await Lab.OpenAsync(Code ?? code) : throw new ReasonException(Refusal);
        }
    }
}
