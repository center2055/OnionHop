using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// The question of the system for admin rights while a connection stands. Somebody can walk away from it, so everything
/// else goes on beside it.
/// </summary>
public sealed class RightsWhileConnectedTests
{
    [Fact]
    public async Task An_engine_that_ends_during_the_question_is_started_again_and_a_yes_still_counts()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var question = new Question(bench);
        var answer = bench.ApplyAsync(ConnectionBench.Blocked);
        await question.IsOpen;

        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        var shot = await bench.UntilConnectedAsync(2);
        Assert.Equal((true, TunnelCarrying.NotApplicable), (shot.SystemProxyOn, shot.Tunnel));
        Assert.False(answer.IsCompleted);

        question.Answer(null);
        Assert.Null(await answer.InTimeAsync());
        await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes, SystemProxyOn: false });
        Assert.Equal(1, question.Times);
    }

    [Fact]
    public async Task A_yes_and_a_no_also_count_in_the_middle_of_a_reconnect()
    {
        foreach (var refusal in new Reason?[] { new(ReasonCode.AdminDeclined), null })
        {
            await using var bench = new ConnectionBench();
            await bench.ConnectedAsync();
            bench.Engine.OnStart = _ => throw new ReasonException(new Reason(ReasonCode.EngineStopped));
            bench.Engine.Session.Exit(ReasonCode.EngineStopped);
            await bench.UntilAsync(shot => shot.State is ConnectionState.Reconnecting { NextTry: not null });
            var question = new Question(bench);
            var answer = bench.ApplyAsync(ConnectionBench.Blocked);
            await question.IsOpen;
            Assert.IsType<ConnectionState.Reconnecting>(bench.Service.Current.State);
            question.Answer(refusal);
            Assert.Equal(refusal, await answer.InTimeAsync());

            // With a no the connection has to come back as it was, and the browser was never outside.
            bench.Engine.OnStart = _ => Task.CompletedTask;
            var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Connected);
            Assert.Equal((refusal is null, refusal is not null), (shot.TrafficBlocked, shot.SystemProxyOn));
            Assert.DoesNotContain("Failed", bench.States);
        }
    }

    /// <summary>On some systems the question stays open for ever.</summary>
    [Fact]
    public async Task Nobody_answers_the_question_and_the_connection_goes_on()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var question = new Question(bench);
        var answer = bench.ApplyAsync(ConnectionBench.Whole);
        await question.IsOpen;
        await bench.RunForAsync(10);
        Assert.False(answer.IsCompleted);
        Assert.NotNull(bench.Service.Current.Traffic);

        await bench.RunUntilAsync(_ => answer.IsCompleted, step: 5);

        Assert.Equal(ReasonCode.AdminDeclined, (await answer.InTimeAsync())?.Code);
        Assert.True(question.IsOver);
        Assert.Equal(["Preparing", "Connecting", "Checking", "Connected"], bench.States);
        Assert.DoesNotContain("restore proxy", bench.Calls.All);
    }

    [Fact]
    public async Task Nobody_answers_the_first_question_and_the_connect_ends()
    {
        await using var bench = new ConnectionBench();
        var question = new Question(bench);
        await bench.ConnectAsync(ConnectionBench.Whole);
        await question.IsOpen;
        await bench.UntilAsync<ConnectionState.NeedsPermission>();
        bench.Time.Advance(TimeSpan.FromMinutes(2));
        Assert.IsType<ConnectionState.NeedsPermission>(bench.Service.Current.State);
        bench.Time.Advance(TimeSpan.FromMinutes(3));

        Assert.Equal(ReasonCode.AdminDeclined, (await bench.FailureAsync()).Code);
        Assert.True(question.IsOver);
    }

    /// <summary>The last wish counts. The window of the system stays if that one needs the rights too.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_newer_wish_takes_the_place_of_the_one_that_waits(bool needsRightsToo)
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var question = new Question(bench);
        var first = bench.ApplyAsync(ConnectionBench.Whole);
        await question.IsOpen;

        var second = bench.ApplyAsync(needsRightsToo ? ConnectionBench.Blocked : ConnectionBench.OnlyPorts);
        Assert.Equal(ReasonCode.Canceled, (await first.InTimeAsync())?.Code);
        if (needsRightsToo) question.Answer(null);
        else await bench.UntilAsync(shot => shot is { State: ConnectionState.Connected, SystemProxyOn: false });

        Assert.Null(await second.InTimeAsync());
        Assert.Equal((1, true), (question.Times, question.IsOver));
        await bench.UntilAsync(shot => shot.State is ConnectionState.Connected && shot.TrafficBlocked == needsRightsToo);
        Assert.Single(bench.Engine.Starts);
    }

    /// <summary>The next question can be open by then. Whoever waited for that one would not notice that Tor has ended.</summary>
    [Fact]
    public async Task The_late_answer_to_a_closed_question_is_not_taken_for_one_to_the_next()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var (closes, mayClose) = (new TaskCompletionSource(), new TaskCompletionSource());
        var (isOpen, answer) = (new TaskCompletionSource(), new TaskCompletionSource());
        var times = 0;
        bench.Helper.OnCall = async (call, cancel) =>
        {
            if (call != "ask for rights") return;
            if (++times == 1)
            {
                isOpen.SetResult();
                await Task.Delay(Timeout.Infinite, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                closes.SetResult();
                await mayClose.Task;
                cancel.ThrowIfCancellationRequested();
            }

            await answer.Task.WaitAsync(cancel);
        };
        var first = bench.ApplyAsync(ConnectionBench.Blocked);
        await isOpen.Task.InTimeAsync();
        var back = bench.ApplyAsync(ConnectionBench.Request);
        await closes.Task.InTimeAsync();

        // The third wish is in the queue before the first question is over.
        var third = bench.Service.ApplyAsync(ConnectionBench.Whole);
        await bench.Service.CleanUpAsync();
        mayClose.SetResult();
        Assert.Equal((ReasonCode.Canceled, null), ((await first.InTimeAsync())?.Code, await back.InTimeAsync()));
        bench.Engine.Session.Exit(ReasonCode.EngineStopped);
        await bench.UntilConnectedAsync(2);

        Assert.Equal((2, false), (times, third.IsCompleted));
        answer.SetResult();
        Assert.Null(await third.InTimeAsync());
    }

    [Fact]
    public async Task A_disconnect_ends_the_question_and_answers_the_wish()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        var question = new Question(bench);
        var answer = bench.ApplyAsync(ConnectionBench.Whole);
        await question.IsOpen;

        await bench.DisconnectAsync();

        Assert.Equal((ReasonCode.Canceled, true), ((await answer.InTimeAsync())?.Code, question.IsOver));
        Assert.Equal(Snapshot.Off with { Version = bench.Service.Current.Version }, bench.Service.Current);
    }

    [Fact]
    public async Task A_question_that_breaks_is_a_no()
    {
        await using var bench = new ConnectionBench();
        await bench.ConnectedAsync();
        bench.Helper.OnCall = (_, _) => throw new InvalidOperationException("no desktop");

        Assert.Equal(ReasonCode.Internal, (await bench.ApplyAsync(ConnectionBench.Whole))?.Code);
        Assert.IsType<ConnectionState.Connected>(bench.Service.Current.State);
    }

    /// <summary>The window of the system.</summary>
    private sealed class Question
    {
        private readonly TaskCompletionSource _isOpen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConnectionBench _bench;

        public Question(ConnectionBench bench)
        {
            _bench = bench;
            bench.Helper.OnCall = async (call, cancel) =>
            {
                if (call != "ask for rights") return;
                _isOpen.TrySetResult();
                try
                {
                    await _answer.Task.WaitAsync(cancel);
                }
                finally
                {
                    IsOver = true;
                }
            };
        }

        public Task IsOpen => _isOpen.Task.InTimeAsync();

        public bool IsOver { get; private set; }

        public int Times => _bench.Calls.All.Count(call => call == "ask for rights");

        public void Answer(Reason? refusal)
        {
            _bench.Helper.AnswerToPermission = refusal;
            _answer.SetResult();
        }
    }
}
