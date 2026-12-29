using OnionHop.App.Start;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Shell;

/// <summary>
/// The one place that brings the changes of the connection to the thread of the window. While it connects there are many
/// more than anybody can see, so at most 8 in a second are shown. The last one always is.
/// </summary>
/// <param name="first">What is shown before anything changes.</param>
/// <param name="time">For the pause between two of them.</param>
/// <param name="post">Runs something on the thread of the window, later.</param>
internal sealed class SnapshotSource(Snapshot first, TimeProvider time, Action<Action> post) : IDisposable
{
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1) / 8;

    private readonly Lock _door = new();
    private Snapshot _latest = first;
    private bool _isWaiting;
    private long? _shownAt;
    private ITimer? _timer;

    /// <summary>Comes on the thread of the window.</summary>
    public event Action<Snapshot>? Changed;

    /// <summary>What the window shows. Only for its thread.</summary>
    public Snapshot Current { get; private set; } = first;

    public static SnapshotSource Of(IConnection connection, TimeProvider time, Action<Action> post)
    {
        var source = new SnapshotSource(connection.Current, time, post);
        connection.Changed += source.Take;

        // Once more, because it can have changed between the two.
        source.Take(connection.Current);
        return source;
    }

    /// <summary>Can be called from any thread and never waits for the window. One that is older than the last does not count.</summary>
    public void Take(Snapshot snapshot)
    {
        lock (_door)
        {
            if (snapshot.Version < _latest.Version) return;
            _latest = snapshot;
            if (_isWaiting) return;
            _isWaiting = true;
            var rest = _shownAt is { } shownAt ? Pause - time.GetElapsedTime(shownAt) : TimeSpan.Zero;
            if (rest <= TimeSpan.Zero)
            {
                post(Show);
                return;
            }

            _timer ??= time.CreateTimer(_ => post(Show), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(rest, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>A state of which the connection knows nothing, on top of the last that it has told.</summary>
    public void Take(ConnectionState state)
    {
        lock (_door) Take(_latest with { State = state });
    }

    public void Dispose() => _timer?.Dispose();

    /// <summary>The last change, also before its turn. Only for the thread of the window.</summary>
    public void Show()
    {
        lock (_door)
        {
            _isWaiting = false;
            _shownAt = time.GetTimestamp();
            Current = _latest;
        }

        Changed?.Invoke(Current);
    }
}
