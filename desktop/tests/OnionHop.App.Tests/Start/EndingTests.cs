using System.Runtime.InteropServices;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Start;

namespace OnionHop.App.Tests.Start;

public sealed class EndingTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly List<string> _done = [];
    private readonly List<string> _log = [];

    /// <summary>#87: whatever ran before the clean-up could keep Tor alive.</summary>
    [Fact]
    public async Task First_everything_is_undone_and_only_then_something_is_saved()
    {
        var undoing = new TaskCompletionSource();
        var ending = Make(undo: () => undoing.Task);

        var end = ending.RunAsync();
        Assert.Empty(_done);
        undoing.SetResult();
        await end;

        Assert.Equal(["undone", "saved"], _done);
    }

    [Fact]
    public async Task However_many_ask_for_the_end_it_happens_once()
    {
        var ending = Make();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(ending.RunAsync)));

        Assert.Equal(["undone", "saved"], _done);
    }

    [Fact]
    public async Task What_fails_does_not_keep_the_rest_and_is_written_down()
    {
        await Make(undo: () => throw new InvalidOperationException("Tor is stuck")).RunAsync();

        Assert.Equal(["saved"], _done);
        Assert.Contains("Tor is stuck", Assert.Single(_log));
    }

    [Fact]
    public async Task After_ten_seconds_it_ends_whatever_hangs()
    {
        var hangs = new TaskCompletionSource();
        var end = Make(undo: () => hangs.Task).RunAsync();

        while (!end.IsCompleted)
        {
            Assert.True(_time.GetUtcNow() - _time.Start <= Ending.Limit, "It waits longer.");
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        await end;
        Assert.True(_time.GetUtcNow() - _time.Start >= Ending.Limit, "It gave up too early.");
        hangs.SetResult();
    }

    /// <summary>#89: .NET ends at once at a signal and leaves the system proxy pointing at nothing.</summary>
    [Theory]
    [InlineData(PosixSignal.SIGTERM)]
    [InlineData(PosixSignal.SIGHUP)]
    [InlineData(PosixSignal.SIGINT)]
    public async Task A_signal_disconnects_first_and_ends_then(PosixSignal signal)
    {
        var undoing = new TaskCompletionSource();
        using var signals = Signals(Make(undo: () => undoing.Task));

        var end = signals.TakeAsync(signal);
        Assert.Empty(_done);
        undoing.SetResult();
        await end;

        Assert.Equal(["undone", "saved", "left"], _done);
    }

    [Fact]
    public async Task A_second_Ctrl_and_C_ends_at_once_but_no_other_second_signal()
    {
        var undoing = new TaskCompletionSource();
        using var signals = Signals(Make(undo: () => undoing.Task));

        var first = signals.TakeAsync(PosixSignal.SIGINT);
        var other = signals.TakeAsync(PosixSignal.SIGTERM);
        Assert.Empty(_done);
        await signals.TakeAsync(PosixSignal.SIGINT);
        Assert.Equal(["left at once"], _done);

        undoing.SetResult();
        await Task.WhenAll(first, other);
    }

    private StopSignals Signals(Ending ending) => new(ending.RunAsync, () => Add("left"), () => Add("left at once"));

    private Ending Make(Func<Task>? undo = null) => new(
        async () =>
        {
            await (undo?.Invoke() ?? Task.CompletedTask);
            Add("undone");
        },
        () =>
        {
            Add("saved");
            return ValueTask.CompletedTask;
        },
        _time,
        _log.Add);

    private void Add(string what)
    {
        lock (_done) _done.Add(what);
    }
}
