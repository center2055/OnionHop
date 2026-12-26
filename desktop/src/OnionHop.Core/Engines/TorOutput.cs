using System.Globalization;
using System.Threading.Channels;
using OnionHop.Core.TorControl;

namespace OnionHop.Core.Engines;

/// <summary>
/// The lines that one Tor prints. They go cleaned into the log, and the last ones are kept for the reason if it ends. Each
/// start has its own, because 3.x once explained a failure with lines of an earlier try.
/// </summary>
internal sealed class TorOutput(LineFilter filter, Action<string> log)
{
    private const int LinesKept = 30;
    private const string ControlPortIsOpen = "Opened Control listener connection (ready) on 127.0.0.1:";

    private readonly TaskCompletionSource<int> _controlPort = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Queue<string> _last = [];

    /// <summary>Tor chooses the port itself, so no other program can take it before. Never done if Tor ends early.</summary>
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
        if (line.Split(ControlPortIsOpen) is [_, var port] && int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) _controlPort.TrySetResult(number);

        line = filter.Clean(line);
        lock (_last)
        {
            if (_last.Count == LinesKept) _last.Dequeue();
            _last.Enqueue(line);
        }

        log($"Tor: {line}");
        _lines.Writer.TryWrite(line);
    }
}
