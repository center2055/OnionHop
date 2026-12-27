using OnionHop.Tunnel;

namespace OnionHop.Platform;

/// <summary>The app's end of the talk with one helper. Answers come in the order of the commands.</summary>
/// <param name="connection">Closed together with this.</param>
/// <param name="code">Whoever has it is the helper. Until then nothing is believed, because any program of the user can connect.</param>
/// <param name="happened">What the helper says by itself, in order.</param>
/// <param name="over">The connection has ended, in whatever way.</param>
internal sealed class HelperTalk(HelperConnection connection, string code, Action<HelperEvent> happened, Action<HelperTalk> over) : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly Queue<TaskCompletionSource<HelperEvent?>> _waiting = new();
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private Task _reading = Task.CompletedTask;
    private bool _isHelper;

    public bool IsOver { get; private set; }

    /// <summary>The first call. Nothing is heard before.</summary>
    public void Begin() => _reading = ReadAsync();

    /// <summary>Null: the helper is gone.</summary>
    public async Task<HelperEvent?> AskAsync(HelperCommand command)
    {
        var answer = new TaskCompletionSource<HelperEvent?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _oneAtATime.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_lock)
            {
                if (IsOver) return null;
                _waiting.Enqueue(answer);
            }

            await connection.SendAsync(command, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Closed, also in the middle of a word. The reading side sees the same and answers everybody who waits.
        }
        finally
        {
            _oneAtATime.Release();
        }

        return await answer.Task.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        connection.Dispose();
        await _reading.ConfigureAwait(false);
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await connection.ReadEventAsync(CancellationToken.None).ConfigureAwait(false) is { } next)
            {
                _isHelper |= next is HelperEvent.Welcome welcome && welcome.Code == code;
                if (next is HelperEvent.Welcome or HelperEvent.Done or HelperEvent.Failed)
                {
                    if (Next() is not { } waiting) break;
                    waiting.TrySetResult(next);

                    // Also news: this helper has put back what an earlier one had left. What it could not it says next.
                    if (next is HelperEvent.Welcome && _isHelper) happened(next);
                }
                else if (_isHelper)
                {
                    happened(next);
                }
                else
                {
                    break;
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException)
        {
            // Killed, or something that is no helper. Both are the end.
        }
        finally
        {
            // Also when a listener has failed: nobody would read the answers any more.
            lock (_lock) IsOver = true;
            connection.Dispose();
            while (Next() is { } waiting) waiting.TrySetResult(null);
            over(this);
        }
    }

    private TaskCompletionSource<HelperEvent?>? Next()
    {
        lock (_lock) return _waiting.TryDequeue(out var next) ? next : null;
    }
}
