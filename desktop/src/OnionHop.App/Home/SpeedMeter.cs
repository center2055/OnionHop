using OnionHop.Core.Connecting;

namespace OnionHop.App.Home;

/// <summary>Works out the speed from the amounts, over the last few seconds, because the engine counts in jumps.</summary>
internal sealed class SpeedMeter
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private readonly Queue<(DateTimeOffset At, TrafficCount Count)> _counts = [];

    /// <returns>Bytes in a second.</returns>
    public (long Down, long Up) Take(TrafficCount? now, DateTimeOffset at)
    {
        // An engine that has started again counts from zero.
        if (now is null || (_counts.Count > 0 && (now.Down < _counts.Last().Count.Down || now.Up < _counts.Last().Count.Up))) _counts.Clear();
        if (now is null) return (0, 0);
        _counts.Enqueue((at, now));
        while (_counts.Count > 2 && at - _counts.Peek().At > Window) _counts.Dequeue();
        var (since, first) = _counts.Peek();
        var seconds = (at - since).TotalSeconds;
        return seconds < 0.5 ? (0, 0) : ((long)((now.Down - first.Down) / seconds), (long)((now.Up - first.Up) / seconds));
    }
}
