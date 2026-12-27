namespace OnionHop.Core.Bridges;

/// <summary>What the user has begun with a click. It ends together with the program, so nothing of it outlives OnionHop.</summary>
internal sealed class Clicks : IAsyncDisposable
{
    private readonly CancellationTokenSource _end = new();
    private readonly Lock _door = new();
    private Task _all = Task.CompletedTask;

    /// <exception cref="OperationCanceledException">The caller cancels, or the program ends.</exception>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> click, CancellationToken cancel)
    {
        CancellationTokenSource over;
        Task<T> work;
        lock (_door)
        {
            // The window stays for a moment after the end has begun.
            if (_end.IsCancellationRequested) throw new OperationCanceledException();
            over = CancellationTokenSource.CreateLinkedTokenSource(cancel, _end.Token);
            work = click(over.Token);
            _all = Task.WhenAll(_all, work);
        }

        using (over) return await work.ConfigureAwait(false);
    }

    /// <summary>Waits for everything that was begun.</summary>
    public async ValueTask DisposeAsync()
    {
        await _end.CancelAsync().ConfigureAwait(false);
        Task all;
        lock (_door) all = _all;
        await all.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _end.Dispose();
    }
}
