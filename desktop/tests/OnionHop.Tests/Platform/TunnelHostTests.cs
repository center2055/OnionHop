using System.IO.Pipes;
using OnionHop.Core.Connecting;
using OnionHop.Platform;
using OnionHop.Tests.FakeTorTests;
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
        Assert.Null(await host.StartAsync(HelperLab.Plan("geoip-xx"), block: false, Cancel));
        Assert.Null(await host.TellTorReadyAsync(true));
        Assert.Null(await host.ReleaseBlockAsync());
        Assert.Null(await host.StopAsync(keepBlock: false));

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

    /// <summary>Another program of the user could connect to the pipe first.</summary>
    [Fact]
    public async Task Whoever_does_not_know_the_code_is_not_the_helper()
    {
        await using var lab = new HelperLab();
        await using var host = new TunnelHost(new Starter(lab) { Code = "a guess" }, lab.Clock);

        Assert.Equal(ReasonCode.HelperDidNotStart, (await host.AskPermissionAsync(Cancel))!.Code);

        await lab.WaitForEndAsync();
    }

    [Fact]
    public async Task A_helper_that_connects_and_says_nothing_is_too_slow()
    {
        await using var lab = new HelperLab();
        var name = $"OnionHop-test-{Guid.NewGuid():N}";
        await using var ours = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var silent = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(ours.WaitForConnectionAsync(Cancel), silent.ConnectAsync(Cancel));
        await using var host = new TunnelHost(new Starter(lab) { Instead = ours }, lab.Clock);

        Assert.Equal(ReasonCode.HelperTooSlow, (await lab.Clock.RunUntilAsync(host.AskPermissionAsync(Cancel)))!.Code);
    }

    /// <summary>3.13 heard "stop" too late, and the tunnel of a canceled connect stayed.</summary>
    [Fact]
    public async Task A_canceled_start_leaves_no_tunnel()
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

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.StartAsync(HelperLab.Plan(), block: false, cancel.Token).WaitAsync(FakeTorLab.Patience, Cancel));

        lab.NothingIsLeft();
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
        await starts.Task.WaitAsync(FakeTorLab.Patience, Cancel);

        await lab.EndAppAsync();

        Assert.Equal(ReasonCode.TunnelStopped, (await starting.WaitAsync(FakeTorLab.Patience, Cancel))!.Code);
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

        Assert.Equal(ReasonCode.TunnelStopped, (await lost.Task.WaitAsync(FakeTorLab.Patience, Cancel)).Code);
        Assert.Equal(ReasonCode.TunnelStopped, (await host.StartAsync(HelperLab.Plan(), block: false, Cancel))!.Code);

        await using var next = new HelperLab { Computer = lab.Computer };
        lab.Computer.Rules = lab.Computer.Adapter = true;
        starter.Lab = next;
        Assert.Null(await host.RepairAsync(Cancel));
        Assert.Equal(2, starter.Questions);
        next.NothingIsLeft();
        await host.DisposeAsync();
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

    private sealed class Starter(HelperLab lab) : IHelperStarter
    {
        public HelperLab Lab { get; set; } = lab;

        public Reason? Refusal { get; set; }

        /// <summary>Null: the one that it was given.</summary>
        public string? Code { get; init; }

        /// <summary>Something else that has connected.</summary>
        public Stream? Instead { get; init; }

        public int Questions { get; private set; }

        public async Task<Stream> StartAsync(string code, CancellationToken cancel)
        {
            Questions++;
            return Refusal is null ? Instead ?? await Lab.OpenAsync(Code ?? code) : throw new ReasonException(Refusal);
        }
    }
}
