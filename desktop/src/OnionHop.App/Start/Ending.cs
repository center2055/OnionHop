namespace OnionHop.App.Start;

/// <summary>
/// The end of the program, from whichever side it comes: Quit, the end of the session, a signal, a crash. First the
/// connection is undone and only then something is saved, so that nothing can keep Tor and the system proxy (#87). It
/// happens once, however many ask for it, and never needs the thread of the window.
/// </summary>
/// <param name="undo">Ends the connection and puts back what it has changed.</param>
/// <param name="save">Everything else.</param>
/// <param name="time">For the limit.</param>
/// <param name="log">Gets what went wrong.</param>
internal sealed class Ending(Func<ValueTask> undo, Func<ValueTask> save, TimeProvider time, Action<string> log)
{
    /// <summary>For everything together. Systems that shut down do not wait much longer.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private readonly Lock _door = new();
    private Task? _work;

    /// <summary>Never fails and is done after <see cref="Limit"/> at the latest.</summary>
    public Task RunAsync()
    {
        lock (_door) return _work ??= Task.Run(WorkAsync);
    }

    private async Task WorkAsync()
    {
        var started = time.GetTimestamp();
        await TryAsync(undo, Limit, "The connection could not be undone");
        await TryAsync(save, Limit - time.GetElapsedTime(started), "Not everything could be saved");
    }

    private async Task TryAsync(Func<ValueTask> step, TimeSpan patience, string problem)
    {
        try
        {
            await Task.Run(async () => await step()).WaitAsync(patience > TimeSpan.Zero ? patience : TimeSpan.Zero, time);
        }
        catch (Exception error)
        {
            log($"{problem}: {error.Message}");
        }
    }
}
