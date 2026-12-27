using System.Collections.Concurrent;

namespace OnionHop.Tests.Cli;

/// <summary>Gives these lines and then waits, as a person does.</summary>
internal sealed class SilentReader(params string[] lines) : TextReader
{
    private readonly BlockingCollection<string> _lines = new(new ConcurrentQueue<string>(lines));
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>All lines were read and it waits for the next.</summary>
    public Task Asked => _asked.Task;

    public void Type(string line) => _lines.Add(line);

    public override string? ReadLine()
    {
        if (_lines.Count == 0) _asked.TrySetResult();
        return _lines.Take();
    }
}
