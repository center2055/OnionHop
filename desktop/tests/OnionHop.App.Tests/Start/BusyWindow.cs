using System.Collections.Concurrent;

namespace OnionHop.App.Tests.Start;

/// <summary>The thread of a window that has something else to do: what comes back to it waits until the test lets it go on.</summary>
internal sealed class BusyWindow : SynchronizationContext
{
    private readonly ConcurrentQueue<Action> _waiting = new();

    /// <summary>Begins something there.</summary>
    public T On<T>(Func<T> work)
    {
        var before = Current;
        SetSynchronizationContext(this);
        try
        {
            return work();
        }
        finally
        {
            SetSynchronizationContext(before);
        }
    }

    public void GoOn() => On(() =>
    {
        while (_waiting.TryDequeue(out var next)) next();
        return true;
    });

    public override void Post(SendOrPostCallback d, object? state) => _waiting.Enqueue(() => d(state));
}
