namespace OnionHop.Core.Connecting;

/// <summary>What all steps of a connection have in common.</summary>
internal static class Step
{
    /// <summary>Only the user cancels. A step that says so has mistaken something else for it (#65).</summary>
    private static Reason ByNobody => new(ReasonCode.Internal, "Canceled by nobody");

    /// <summary>
    /// One step while the engine runs. If the engine dies the step ends at once, because by itself it would only run into
    /// its own time limit (#81). In every case the step is really over afterwards, so nothing it does can come after the undo.
    /// </summary>
    /// <param name="step">Gives null if it went well.</param>
    /// <param name="ifTooSlow">The reason if a time limit inside the step has ended it.</param>
    /// <param name="exited">Done when the engine is gone.</param>
    /// <param name="cancel">Only from outside, never because of a time limit.</param>
    public static async Task<Reason?> RunAsync(Func<CancellationToken, Task<Reason?>> step, ReasonCode ifTooSlow, Task<Reason> exited, CancellationToken cancel)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var work = StartedAsync();
        await Task.WhenAny((Task)work, exited).ConfigureAwait(false);
        if (!work.IsCompleted) await over.CancelAsync().ConfigureAwait(false);

        Reason? problem;
        try
        {
            problem = await work.ConfigureAwait(false);
            if (problem?.Code == ReasonCode.Canceled) problem = ByNobody;
        }
        catch (Exception error) when (!cancel.IsCancellationRequested)
        {
            problem = ReasonFor(error, ifTooSlow);
        }

        // Not every step hears a cancel. The next one must not begin after it.
        cancel.ThrowIfCancellationRequested();

        // Without the engine every step fails, so what the step says is not the reason. And a step can go well on an engine
        // that has just died, which is the end all the same.
        return exited.IsCompleted ? await exited.ConfigureAwait(false) : problem;

        // So that a step that fails at once fails like all others.
        async Task<Reason?> StartedAsync() => await step(over.Token).ConfigureAwait(false);
    }

    /// <summary>For an error that is not the wish of the user to stop. A time limit in the program is not one either (#65).</summary>
    public static Reason ReasonFor(Exception error, ReasonCode ifTooSlow) => error switch
    {
        ReasonException { Reason.Code: ReasonCode.Canceled } => ByNobody,
        ReasonException known => known.Reason,
        OperationCanceledException => new Reason(ifTooSlow, "It took too long"),
        _ => new Reason(ReasonCode.Internal, error.GetType().Name),
    };
}
