using System.Globalization;
using System.Threading.Channels;
using OnionHop.Core.Log;
using OnionHop.Core.TorControl;

namespace OnionHop.Core.Engines;

/// <summary>
/// The lines that one engine prints. They go cleaned into the log, and the last ones are kept for the reason if it ends.
/// Each start has its own, because 3.x once explained a failure with lines of an earlier try.
/// </summary>
/// <param name="name">Stands before every line in the log.</param>
/// <param name="controlPortIsOpen">What the engine prints in front of the port where it listens to us.</param>
/// <param name="filter">Cleans every line.</param>
/// <param name="log">Gets the cleaned lines.</param>
/// <param name="detail">While it is on, the log has also the lines that say nothing to anybody.</param>
/// <param name="hasTunnel">While there is one, a program that knows only an address has asked Tor for it before.</param>
internal sealed class EngineOutput(string name, string controlPortIsOpen, LineFilter filter, Action<string> log, LogDetail? detail = null, Func<bool>? hasTunnel = null)
{
    private const int LinesKept = 30;

    private readonly TaskCompletionSource<int> _controlPort = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Queue<string> _last = [];

    /// <summary>The engine chooses the port itself, so no other program can take it before. Never done if it ends early.</summary>
    public Task<int> ControlPort => _controlPort.Task;

    /// <summary>All cleaned lines, for one reader.</summary>
    public ChannelReader<string> Lines => _lines.Reader;

    public IReadOnlyList<string> LastLines
    {
        get
        {
            lock (_last) return [.. _last];
        }
    }

    public void Take(string line)
    {
        if (line.Split(controlPortIsOpen) is [_, var port] && int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) _controlPort.TrySetResult(number);

        line = filter.Clean(line);
        var saysNothing = TorMessages.SaysNothing(line) || (TorMessages.WarnsOfAddress(line) && hasTunnel?.Invoke() == true);
        if (!saysNothing || detail?.Until is not null) log($"{name}: {line}");

        // Of these there can be hundreds, and then the reason for an end would no longer be among the last ones.
        if (saysNothing || TorMessages.IsDetail(line)) return;
        lock (_last)
        {
            if (_last.Count == LinesKept) _last.Dequeue();
            _last.Enqueue(line);
        }

        _lines.Writer.TryWrite(line);
    }
}
