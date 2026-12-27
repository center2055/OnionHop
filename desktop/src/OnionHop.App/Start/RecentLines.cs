using OnionHop.Core.Log;

namespace OnionHop.App.Start;

/// <summary>The last things that happened, without anything that could hurt somebody. For the report after a crash.</summary>
internal sealed class RecentLines(Redactor redactor, TimeProvider time)
{
    private const int Most = 200;

    private readonly Lock _door = new();
    private readonly Queue<string> _lines = new();

    /// <summary>From any thread. Never fails.</summary>
    public void Add(string text)
    {
        // Always the same calendar and digits. In 3.8.3 a Persian computer wrote dates that nobody else could read.
        var line = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{time.GetUtcNow():yyyy-MM-dd HH:mm:ss} {redactor.Clean(text)}");
        lock (_door)
        {
            _lines.Enqueue(line);
            if (_lines.Count > Most) _lines.Dequeue();
        }
    }

    /// <summary>For somebody who wants nothing to be left of a connection.</summary>
    public void Clear()
    {
        lock (_door) _lines.Clear();
    }

    public IReadOnlyList<string> All()
    {
        lock (_door) return [.. _lines];
    }
}
