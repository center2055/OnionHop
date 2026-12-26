using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.Versioning;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Windows;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Platform;

/// <summary>The pipe of the app on a real Windows. No helper is started and nobody is asked: the test connects by itself.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsHelperStarterTests
{
    private readonly FastClock _clock = new();

    public WindowsHelperStarterTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these pipes.");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_helper_reaches_the_app_with_its_start_line()
    {
        HelperStart? seen = null;
        NamedPipeClientStream? client = null;
        var starter = new WindowsHelperStarter(async start =>
        {
            seen = HelperStart.Parse(start.Arguments);
            client = new NamedPipeClientStream(".", start.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(Cancel);
            return new TaskCompletionSource<int>().Task;
        }, _clock);

        await using var app = await starter.StartAsync("c3D4", Cancel);

        // Nothing is kept in between: a word counts as sent when the other side has read it.
        var heard = new byte[1];
        await Task.WhenAll(client!.WriteAsync("x"u8.ToArray(), Cancel).AsTask(), app.ReadExactlyAsync(heard, Cancel).AsTask());
        Assert.Equal("x"u8, heard);
        Assert.Equal(("c3D4", Environment.ProcessId), (seen!.Code, seen.App));
        await client.DisposeAsync();
    }

    [Fact]
    public async Task A_helper_that_ends_at_once_is_no_long_wait()
    {
        var starter = new WindowsHelperStarter(_ => Task.FromResult(Task.FromResult(1)), _clock);

        var error = await Assert.ThrowsAsync<ReasonException>(() => starter.StartAsync("c3D4", Cancel).WaitAsync(FakeTorLab.Patience, Cancel));

        Assert.Equal(new Reason(ReasonCode.HelperDidNotStart, "The helper ended at once with code 1."), error.Reason);
    }

    /// <summary>It runs under the account of another person, and Windows may not let the app watch it. It works all the same.</summary>
    [Fact]
    public async Task A_helper_that_cannot_be_watched_is_waited_for()
    {
        NamedPipeClientStream? client = null;
        var connecting = Task.CompletedTask;
        var starter = new WindowsHelperStarter(start =>
        {
            client = new NamedPipeClientStream(".", start.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            connecting = Task.Delay(100, Cancel).ContinueWith(_ => client.ConnectAsync(Cancel), Cancel, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            return Task.FromResult(Task.FromException<int>(new Win32Exception(5)));
        }, _clock);

        await using var app = await starter.StartAsync("c3D4", Cancel).WaitAsync(FakeTorLab.Patience, Cancel);

        await connecting;
        await client!.DisposeAsync();
    }

    /// <summary>Such as one that a virus scanner ends in its first moment.</summary>
    [Fact]
    public async Task A_helper_that_connects_and_is_gone_at_once_has_a_reason()
    {
        var starter = new WindowsHelperStarter(async start =>
        {
            await using var client = new NamedPipeClientStream(".", start.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(Cancel);
            return new TaskCompletionSource<int>().Task;
        }, _clock);

        var error = await Assert.ThrowsAsync<ReasonException>(() => starter.StartAsync("c3D4", Cancel).WaitAsync(FakeTorLab.Patience, Cancel));

        Assert.Equal(ReasonCode.HelperDidNotStart, error.Reason.Code);
    }

    [Theory]
    [InlineData(1223, ReasonCode.AdminDeclined)]
    [InlineData(2, ReasonCode.HelperDidNotStart)]
    public void A_no_of_the_user_is_told_apart_from_a_missing_file(int windows, ReasonCode expected) =>
        Assert.Equal(expected, WindowsHelperStarter.ReasonOf(new Win32Exception(windows)).Code);

    /// <summary>The time only counts from the answer of the user on.</summary>
    [Fact]
    public async Task A_helper_that_never_comes_has_a_time_limit_but_the_user_has_none()
    {
        var answer = new TaskCompletionSource<Task<int>>();
        var starter = new WindowsHelperStarter(_ => answer.Task, _clock);
        var starting = starter.StartAsync("c3D4", Cancel);
        for (var minute = 0; minute < 10; minute++) _clock.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(50, Cancel);
        Assert.False(starting.IsCompleted);

        answer.SetResult(new TaskCompletionSource<int>().Task);

        var error = await Assert.ThrowsAsync<ReasonException>(() => _clock.RunUntilAsync(starting));
        Assert.Equal(ReasonCode.HelperTooSlow, error.Reason.Code);
    }

    [Fact]
    public async Task A_cancel_does_not_wait_for_the_question()
    {
        using var cancel = new CancellationTokenSource();
        var starter = new WindowsHelperStarter(_ => new TaskCompletionSource<Task<int>>().Task, _clock);

        var starting = starter.StartAsync("c3D4", cancel.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting.WaitAsync(FakeTorLab.Patience, Cancel));
    }

    /// <summary>A portable version brings its own helper, and no version takes the one of another.</summary>
    [Fact]
    public void The_protected_helper_of_this_version_comes_first()
    {
        var root = Directory.CreateTempSubdirectory("places-").FullName;
        try
        {
            var folders = new ProtectedFolders(root);
            Assert.Equal(Path.Combine(root, "app", "OnionHopHelper.exe"), WindowsHelperStarter.HelperFile(folders, Path.Combine(root, "app")));

            Directory.CreateDirectory(folders.CoreOfThisVersion);
            var own = Path.Combine(folders.CoreOfThisVersion, "OnionHopHelper.exe");
            File.WriteAllText(own, "");
            Assert.Equal(own, WindowsHelperStarter.HelperFile(folders, Path.Combine(root, "app")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
