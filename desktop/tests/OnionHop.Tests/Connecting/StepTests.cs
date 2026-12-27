using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Connecting;

public sealed class StepTests
{
    /// <summary>Some calls into the system cannot be cancelled. The next step must not begin all the same.</summary>
    [Fact]
    public async Task A_step_that_does_not_hear_the_cancel_and_goes_well_is_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        var (isOver, runs) = (new TaskCompletionSource<Reason?>(), new TaskCompletionSource<Reason>().Task);
        var step = Step.RunAsync(_ => isOver.Task, ReasonCode.NoTraffic, runs, cancel.Token);
        await cancel.CancelAsync();
        Assert.False(step.IsCompleted);
        isOver.SetResult(null);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => step);
    }
}
