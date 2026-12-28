using System.Net.Sockets;
using System.Runtime.Versioning;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Linux;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

/// <summary>The socket of the app on a real Linux. Nobody is asked and no helper is started. A real one is in ci/tunnel-linux.sh.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxHelperStarterTests
{
    private static readonly Task Never = new TaskCompletionSource().Task;
    private static readonly Task<(int, string)> NeverEnds = new TaskCompletionSource<(int, string)>().Task;

    private readonly FastClock _clock = new();
    private int _deleted;

    public LinuxHelperStarterTests() => Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has these sockets.");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Every user can see the names of these sockets, so the name alone proves nothing.</summary>
    [Fact]
    public async Task Somebody_who_is_not_root_does_not_pass_for_the_helper()
    {
        Assert.SkipWhen(Environment.IsPrivilegedProcess, "These tests run as root.");
        using var other = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        var starter = Starter(start =>
        {
            Assert.Equal(("c3D4", Environment.ProcessId), (HelperStart.Parse(start.Arguments)!.Code, start.App));
            other.Connect(new UnixDomainSocketEndPoint($"\0{start.Pipe}"));
            return new AskedHelper(Task.CompletedTask, NeverEnds, Delete);
        });

        var starting = starter.StartAsync("c3D4", Cancel);

        Assert.Equal(0, await other.ReceiveAsync(new byte[1], Cancel).AsTask().InTimeAsync());
        Assert.False(starting.IsCompleted);
        Assert.Equal(ReasonCode.HelperTooSlow, (await Assert.ThrowsAsync<ReasonException>(() => _clock.RunUntilAsync(starting))).Reason.Code);
    }

    [Fact]
    public async Task A_closed_window_for_the_password_is_told_and_the_copy_for_root_goes()
    {
        var starter = Starter(_ => new AskedHelper(Task.CompletedTask, Task.FromResult((126, "Request dismissed")), Delete));

        var error = await Assert.ThrowsAsync<ReasonException>(() => starter.StartAsync("c3D4", Cancel).InTimeAsync());

        Assert.Equal(ReasonCode.AdminDeclined, error.Reason.Code);
        Assert.Equal(1, _deleted);
    }

    /// <summary>The time only counts from the answer of the user on.</summary>
    [Fact]
    public async Task A_helper_that_never_comes_has_a_time_limit_but_the_user_has_none()
    {
        var answer = new TaskCompletionSource();
        var starting = Starter(_ => new AskedHelper(answer.Task, NeverEnds, Delete)).StartAsync("c3D4", Cancel);
        for (var minute = 0; minute < 10; minute++) _clock.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(50, Cancel);
        Assert.False(starting.IsCompleted);

        answer.SetResult();

        Assert.Equal(ReasonCode.HelperTooSlow, (await Assert.ThrowsAsync<ReasonException>(() => _clock.RunUntilAsync(starting))).Reason.Code);
    }

    [Fact]
    public async Task A_cancel_does_not_wait_for_the_question()
    {
        using var cancel = new CancellationTokenSource();
        var starting = Starter(_ => new AskedHelper(Never, NeverEnds, Delete)).StartAsync("c3D4", cancel.Token);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting.InTimeAsync());
        Assert.Equal(1, _deleted);
    }

    private LinuxHelperStarter Starter(Func<HelperStart, AskedHelper> run) => new(run, () => HelperTraces.None, _clock);

    private void Delete() => _deleted++;
}
