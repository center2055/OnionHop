using System.Threading.Channels;
using OnionHop.Core.Connecting;

namespace OnionHop.Cli;

/// <summary>
/// Writes down what happens to a connection. It has a queue of its own, because a console can stand still: on Windows some
/// marked text in the window stops every program that writes there. The connection must never wait for that.
/// </summary>
internal sealed class Narrator : IAsyncDisposable
{
    private readonly ConnectionService _service;
    private readonly Terminal _terminal;
    private readonly Channel<Item> _items = Channel.CreateUnbounded<Item>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _lock = new();
    private readonly List<Waiter> _waiters = [];
    private readonly Task _work;
    private Snapshot _told;
    private volatile bool _isJson;

    public Narrator(ConnectionService service, Terminal terminal)
    {
        (_service, _terminal, _told) = (service, terminal, service.Current);
        _service.Changed += Tell;
        _work = WriteAsync();
    }

    /// <summary>JSON for the snapshots that follow.</summary>
    public bool IsJson
    {
        get => _isJson;
        set => _isJson = value;
    }

    /// <summary>A line of the log, cleaned already.</summary>
    public void Log(string line) => _items.Writer.TryWrite(new Item(null, line));

    /// <summary>The first snapshot after this version that is meant, when it has been written down.</summary>
    public Task<Snapshot> UntilAsync(long version, Func<ConnectionState, bool> isIt, CancellationToken stop)
    {
        var waiter = new Waiter(shot => shot.Version > version && isIt(shot.State), new(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_lock)
        {
            if (waiter.IsIt(_told)) return Task.FromResult(_told);
            _waiters.Add(waiter);
        }

        return waiter.Found.Task.WaitAsync(stop);
    }

    /// <summary>After everything that came until now has been written.</summary>
    public async ValueTask DisposeAsync()
    {
        _service.Changed -= Tell;
        _items.Writer.TryComplete();
        await _work;
    }

    private void Tell(Snapshot now) => _items.Writer.TryWrite(new Item(now, null));

    private async Task WriteAsync()
    {
        var lastJson = "";

        // Not on the thread of whoever has created this.
        await Task.Yield();
        await foreach (var (now, log) in _items.Reader.ReadAllAsync())
        {
            if (log is not null) _terminal.Warn(log);
            if (now is null) continue;

            foreach (var line in TextReport.News(_told, now))
            {
                if (line.IsProblem) _terminal.Warn(line.Text);
                else if (!IsJson) _terminal.Say(line.Text);
            }

            if (IsJson && JsonReport.Line(now) is var json && json != lastJson)
            {
                _terminal.Say(json);
                lastJson = json;
            }

            lock (_lock)
            {
                _told = now;
                foreach (var waiter in _waiters.Where(waiter => waiter.IsIt(now))) waiter.Found.TrySetResult(now);
                _waiters.RemoveAll(waiter => waiter.Found.Task.IsCompleted);
            }
        }
    }

    private sealed record Item(Snapshot? Now, string? Log);

    private sealed record Waiter(Func<Snapshot, bool> IsIt, TaskCompletionSource<Snapshot> Found);
}
