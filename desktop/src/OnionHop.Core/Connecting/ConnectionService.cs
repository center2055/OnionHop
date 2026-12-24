using System.Threading.Channels;

namespace OnionHop.Core.Connecting;

/// <summary>
/// Owns the connection. All commands and all news go through one queue to one loop, and only that loop writes
/// <see cref="Current"/>. So fast clicks do no harm, and no news can overtake another.
/// </summary>
public sealed class ConnectionService : IAsyncDisposable
{
    private readonly ConnectionParts _parts;
    private readonly Channel<Command> _commands = Channel.CreateUnbounded<Command>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _loop;
    private volatile Snapshot _current = Snapshot.Off;

    // From here on only the loop reads and writes.
    private readonly List<TaskCompletionSource> _waitingForTheEnd = [];
    private CancellationTokenSource? _stop;
    private Task _run = Task.CompletedTask;
    private Task _cancel = Task.CompletedTask;
    private ConnectionRequest? _next;
    private bool _closing;

    public ConnectionService(ConnectionParts parts)
    {
        _parts = parts;
        _loop = LoopAsync();
    }

    /// <summary>Every change in order, on the loop itself. So a listener is quick and never waits for a method of this class.</summary>
    public event Action<Snapshot>? Changed;

    /// <summary>Can be read from any thread.</summary>
    public Snapshot Current => _current;

    /// <summary>
    /// Begins to connect, or does nothing if a connection stands or is on its way. Done when the wish has been taken; the
    /// rest is told by <see cref="Changed"/>.
    /// </summary>
    public Task ConnectAsync(ConnectionRequest request)
    {
        // Never connect with less than was asked for: people would believe that they are covered.
        if (request.Coverage is not (Coverage.PortOnly or Coverage.Browser) || request.Block || request.Share is not null
            || request.Bridges.Policy is not (BridgePolicy.Automatic or BridgePolicy.Never) || request.Engine != _parts.Engine.Kind)
        {
            throw new NotSupportedException("This connection cannot be made as it was asked for.");
        }

        return SendAsync(done => new Command.Connect(request, done));
    }

    /// <summary>Also cancels. Done only when the system proxy is as before and the engine is gone.</summary>
    public Task DisconnectAsync() => SendAsync(done => new Command.Disconnect(done, ForGood: false));

    public async ValueTask DisposeAsync()
    {
        try
        {
            await SendAsync(done => new Command.Disconnect(done, ForGood: true)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Somebody else was faster. The loop below ends when that is done.
        }

        await _loop.ConfigureAwait(false);
    }

    private Task SendAsync(Func<TaskCompletionSource, Command> command)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException.ThrowIf(!_commands.Writer.TryWrite(command(done)), this);
        return done.Task;
    }

    private async Task LoopAsync()
    {
        await foreach (var command in _commands.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (command is Command.Ended) await RunIsOverAsync().ConfigureAwait(false);
            try
            {
                Handle(command);
            }
            catch (Exception error)
            {
                // Without the loop nothing would ever be undone, so it goes on whatever happens.
                _parts.Log($"Unexpected in the loop: {error}");
            }
        }
    }

    /// <summary>To tell its end was the last act of the run, so this does not keep the loop waiting.</summary>
    private async Task RunIsOverAsync()
    {
        try
        {
            await Task.WhenAll(_run, _cancel).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            _parts.Log($"A step failed when it was cancelled: {error}");
        }
    }

    private void Handle(Command command)
    {
        switch (command)
        {
            case Command.Connect connect when _closing:
                connect.Taken.SetException(new ObjectDisposedException(nameof(ConnectionService)));
                break;

            case Command.Connect connect:
                if (_stop is null) Start(connect.Request);
                else if (Current.State is ConnectionState.Disconnecting) _next = connect.Request;
                connect.Taken.SetResult();
                break;

            case Command.Disconnect disconnect:
                _next = null;
                _closing |= disconnect.ForGood;
                _waitingForTheEnd.Add(disconnect.Gone);
                if (_stop is null)
                {
                    Rest(new ConnectionState.Off());
                }
                else if (!_stop.IsCancellationRequested)
                {
                    Show(Current with { State = new ConnectionState.Disconnecting() });

                    // Not on the loop: whatever hears the cancel goes on at once, and an undo can block.
                    _cancel = _stop.CancelAsync();
                }

                break;

            case Command.News news:
                // What the run did before it heard of the stop must not bring back an old state.
                var next = news.Change(Current);
                Show(Current.State is ConnectionState.Disconnecting ? next with { State = Current.State } : next);
                break;

            case Command.Ended(var end):
                var byUser = _stop!.IsCancellationRequested;
                _stop.Dispose();
                _stop = null;
                _parts.Log($"Connection over: {end.Reason}");
                Show(Current with { CleanUpNeeded = Current.CleanUpNeeded || !end.Clean });
                Rest(byUser ? new ConnectionState.Off() : new ConnectionState.Failed(FailureReport.Of(end.Reason)));
                break;
        }
    }

    private void Start(ConnectionRequest request)
    {
        Show(AtRest() with { State = new ConnectionState.Preparing(PrepareStep.Files), Coverage = request.Coverage });
        _stop = new CancellationTokenSource();
        _cancel = Task.CompletedTask;
        var stop = _stop.Token;
        var run = new ConnectionRun(request, _parts, change => _commands.Writer.TryWrite(new Command.News(change)));

        // On a thread of its own, so that a step that blocks cannot keep the loop from hearing a cancel.
        _run = Task.Run(async () => _commands.Writer.TryWrite(new Command.Ended(await run.RunAsync(stop).ConfigureAwait(false))), CancellationToken.None);
    }

    /// <summary>Nothing runs any more. A failure keeps its tries, because Home shows them.</summary>
    private void Rest(ConnectionState state)
    {
        Show(AtRest() with { State = state, Attempts = state is ConnectionState.Failed ? Current.Attempts : [] });
        foreach (var gone in _waitingForTheEnd) gone.SetResult();
        _waitingForTheEnd.Clear();

        if (_closing) _commands.Writer.TryComplete();
        if (_next is not { } request) return;
        _next = null;
        Start(request);
    }

    /// <summary>What could not be put back stays true after the end.</summary>
    private Snapshot AtRest() => Snapshot.Off with { SystemProxyOn = Current.SystemProxyOn, CleanUpNeeded = Current.CleanUpNeeded };

    private void Show(Snapshot next)
    {
        next = next with { Version = Current.Version };
        if (next == Current) return;

        next = next with { Version = next.Version + 1 };
        _current = next;
        foreach (var listener in Delegate.EnumerateInvocationList(Changed))
        {
            try
            {
                listener(next);
            }
            catch (Exception error)
            {
                // One broken page must not keep the news from the others.
                _parts.Log($"A listener failed: {error}");
            }
        }
    }

    private abstract record Command
    {
        public sealed record Connect(ConnectionRequest Request, TaskCompletionSource Taken) : Command;

        public sealed record Disconnect(TaskCompletionSource Gone, bool ForGood) : Command;

        public sealed record News(Func<Snapshot, Snapshot> Change) : Command;

        public sealed record Ended(RunEnd End) : Command;
    }
}
