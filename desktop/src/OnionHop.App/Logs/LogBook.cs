using System.Collections.Immutable;
using OnionHop.Core.Log;

namespace OnionHop.App.Logs;

/// <summary>
/// What has happened since the start, without anything that could hurt somebody. It is only in memory. The page shows it, and
/// its last lines stand in the reports.
/// </summary>
/// <param name="redactor">Every line goes through it, whoever has written it (#81, #98).</param>
/// <param name="time">For the time of each line.</param>
internal sealed class LogBook(Redactor redactor, TimeProvider time)
{
    public const int Most = 50_000;

    /// <summary>So many go at once. One by one each new line would move all the others.</summary>
    private const int Dropped = 5_000;

    private const int InReport = 200;

    private readonly Lock _door = new();
    private readonly List<LogLine> _lines = [];
    private long _number;

    /// <summary>On any thread, also when the lines are cleared.</summary>
    public event Action? Changed;

    /// <summary>For what is not a line and stands beside them in a report.</summary>
    public Redactor Redactor { get; } = redactor;

    public bool IsEmpty
    {
        get
        {
            lock (_door) return _lines.Count == 0;
        }
    }

    /// <summary>The number of the first line that is still there, or of the next one.</summary>
    public long Oldest
    {
        get
        {
            lock (_door) return _lines.Count == 0 ? _number + 1 : _lines[0].Number;
        }
    }

    /// <summary>From any thread. Never fails.</summary>
    public void Add(string text)
    {
        var clean = Redactor.Clean(text);
        lock (_door)
        {
            _lines.Add(LogLine.Of(++_number, time.GetLocalNow(), clean));
            if (_lines.Count > Most) _lines.RemoveRange(0, Dropped);
        }

        Changed?.Invoke();
    }

    /// <summary>Forgets the lines up to this one. Later ones may not have been seen yet.</summary>
    public void Clear(long upTo)
    {
        lock (_door) _lines.RemoveRange(0, PlaceAfter(upTo));
        Changed?.Invoke();
    }

    /// <summary>The oldest first.</summary>
    /// <param name="number">Only the ones that came after this one. 0: all.</param>
    public ImmutableArray<LogLine> After(long number)
    {
        lock (_door) return [.. _lines[PlaceAfter(number)..]];
    }

    /// <summary>For a report.</summary>
    public IReadOnlyList<string> Last()
    {
        lock (_door) return [.. _lines.TakeLast(InReport).Select(line => line.ToString())];
    }

    /// <summary>They have no gaps.</summary>
    private int PlaceAfter(long number) => _lines.Count == 0 ? 0 : (int)Math.Clamp(number - _lines[0].Number + 1, 0, _lines.Count);
}
