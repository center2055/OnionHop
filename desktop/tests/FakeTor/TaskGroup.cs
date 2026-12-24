using System.Net.Sockets;

namespace FakeTor;

/// <summary>All work in the background of one FakeTor. The end waits for every part of it, and a mistake in one is never lost.</summary>
internal sealed class TaskGroup(Action failed) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _tasks = [];

    /// <summary>The first one. It can also come after the end has begun, so only after StopAsync it is sure that there is none.</summary>
    public Exception? Mistake { get; private set; }

    public void Run(Func<CancellationToken, Task> work)
    {
        // It is on the list before it begins, and it begins outside of the lock because it may start more work.
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _tasks.RemoveAll(task => task.IsCompleted);
            _tasks.Add(done.Task);
        }
        _ = WatchAsync(work, done);
    }

    public async Task StopAsync()
    {
        await _stop.CancelAsync();
        while (Next() is { } task)
            await task;
    }

    public void Dispose() => _stop.Dispose();

    private Task? Next()
    {
        lock (_gate)
            return _tasks.Find(task => !task.IsCompleted);
    }

    private async Task WatchAsync(Func<CancellationToken, Task> work, TaskCompletionSource done)
    {
        try
        {
            await work(_stop.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // The other end is gone or FakeTor stops. Both are normal.
        }
#pragma warning disable CA1031 // Whatever it is, the test has to see it.
        catch (Exception e)
        {
            lock (_gate)
                Mistake ??= e;
            failed();
        }
#pragma warning restore CA1031
        finally
        {
            done.SetResult();
        }
    }
}
