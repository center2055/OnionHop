namespace OnionHop.Core.Log;

/// <summary>
/// Whether Tor and the tunnel program say much more than usual, to find out why something does not work. It ends by itself,
/// because nobody thinks of it later and such a log is hundreds of lines a minute.
/// </summary>
public sealed class LogDetail : IDisposable
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(10);

    private readonly TimeProvider _time;
    private readonly ITimer _end;
    private readonly Lock _door = new();
    private DateTimeOffset? _until;

    /// <param name="time">For the end.</param>
    public LogDetail(TimeProvider time)
    {
        _time = time;
        _end = time.CreateTimer(_ => Set(false), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>On any thread.</summary>
    public event Action? Changed;

    /// <summary>Null: Tor says what it always says.</summary>
    public DateTimeOffset? Until
    {
        get
        {
            lock (_door) return _until;
        }
    }

    public void Set(bool isOn)
    {
        lock (_door)
        {
            if (isOn == _until is not null) return;
            _until = isOn ? _time.GetUtcNow() + Length : null;
        }

        _end.Change(isOn ? Length : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Changed?.Invoke();
    }

    public void Dispose() => _end.Dispose();
}
