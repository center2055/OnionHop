using System.Threading.Channels;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Relays;
using OnionHop.Core.Storage;
using OnionHop.Tunnel;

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
    private readonly List<TaskCompletionSource> _waitingForCleanUp = [];

    /// <summary>What the run was asked, and what to answer if it ends before it has.</summary>
    private readonly List<(Task Answer, Action<Reason> GiveUp)> _questions = [];

    /// <summary>Null: nothing is going on. Everything that takes time has one, also what is no connection.</summary>
    private CancellationTokenSource? _stop;

    private ConnectionRun? _run;
    private Task _work = Task.CompletedTask;
    private Task _cancel = Task.CompletedTask;
    private ConnectionRequest? _next;

    /// <summary>The last click on Connect that went to a run. If that is just ending by itself, it never hears of it.</summary>
    private Click? _click;

    /// <summary>What the run follows, in the words of the user, and what it was asked after that.</summary>
    private ConnectionRequest? _followed;

    private Click? _asked;
    private bool _closing;

    private sealed record Click(Task<Reason?> Taken, ConnectionRequest Request);

    /// <summary>With the real Tor. What it is given stays with the caller, who disposes this first.</summary>
    /// <param name="computer">The computer it runs on.</param>
    /// <param name="data">Has the memory of the networks.</param>
    /// <param name="supply">The known bridges. They are renewed while a connection stands.</param>
    /// <param name="helper">Is only asked for admin rights if a connection needs them.</param>
    public ConnectionService(ComputerParts computer, UserData data, BridgeSupply supply, ITunnelHost helper)
        : this(RealParts.Of(computer, data, supply, helper, new RouteClient(computer.Time)))
    {
    }

    internal ConnectionService(ConnectionParts parts)
    {
        _parts = parts;
        _loop = LoopAsync();
        _parts.Tunnel.Host.Happened += Hear;
    }

    /// <summary>Every change in order, on the loop itself. So a listener is quick and never waits for a method of this class.</summary>
    public event Action<Snapshot>? Changed;

    /// <summary>Can be read from any thread. Whoever listens to <see cref="Changed"/> first and then looks here misses nothing.</summary>
    public Snapshot Current => _current;

    /// <summary>A connection stands or is on its way. One that is being undone only makes room for the next.</summary>
    private bool TakesWishes => _run is not null && Current.State is not ConnectionState.Disconnecting;

    /// <summary>Why this version cannot do that at all, known before anything starts. Null: it can be tried.</summary>
    public Reason? WhyNot(ConnectionRequest request) => Cover.WhyNot(request, _parts.Tunnel);

    /// <summary>
    /// Where the user seems to be, by two letters, as a connect sees it. Whoever gets bridges for a country asks here first,
    /// because a connect only takes those for this one. Asks nobody. Null: nobody knows.
    /// </summary>
    /// <param name="chosen">The country in the settings, or null.</param>
    public string? CountryOf(string? chosen) => _parts.Bridges.CountryOf(chosen, _parts.Network.Memory.Load(), _parts.Time.GetUtcNow());

    /// <summary>
    /// Begins to connect. If a connection stands or is on its way, it takes the new wishes instead. Done when the wish has
    /// been taken; the rest is told by <see cref="Changed"/>.
    /// </summary>
    public Task ConnectAsync(ConnectionRequest request) => SendAsync<bool>(done => new Command.Connect(request, done));

    /// <summary>
    /// Changes a connection that stands or is on its way, without letting programs out past Tor meanwhile. Does nothing while
    /// off. Null: it is taken. Otherwise the connection goes on as before.
    /// </summary>
    public Task<Reason?> ApplyAsync(ConnectionRequest request) => SendAsync<Reason?>(done => new Command.Apply(request, done));

    /// <summary>New relays for new connections.</summary>
    /// <param name="app">Null: for everything. A program needs a rule of its own that leads it through Tor.</param>
    public Task<NewRouteResult> NewRouteAsync(AppMatcher? app = null) => SendAsync<NewRouteResult>(done => new Command.NewRoute(app, done));

    /// <summary>
    /// Asks the websites at once which address they see, and not only in some minutes. Until the answer the exit is unknown.
    /// Does nothing without a connection.
    /// </summary>
    public Task LookAgainAsync() => SendAsync(done => new Command.LookAgain(done));

    /// <summary>The relays that a user can choose, from the list of the Tor that is connected. Null: there is none, or it does not tell.</summary>
    public async Task<RelayList?> ReadRelaysAsync(CancellationToken cancel)
    {
        var engine = await SendAsync<ITorSession?>(done => new Command.FindEngine(done)).ConfigureAwait(false);
        return engine is null ? null : await engine.ReadRelaysAsync(cancel).ConfigureAwait(false);
    }

    /// <summary>Also cancels. Done only when everything on this computer is as before and the engine is gone.</summary>
    public Task DisconnectAsync() => SendAsync(done => new Command.Disconnect(done, ForGood: false));

    /// <summary>
    /// The button that lets everything out again, past Tor. This also disconnects. If the helper that holds the block is gone,
    /// it takes a new one, for which the system asks the user. Null: nothing is blocked any more.
    /// </summary>
    public async Task<Reason?> ReleaseTrafficAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        if (Current.HasBlock) await RepairAsync().ConfigureAwait(false);
        return Current.HasBlock ? new Reason(ReasonCode.BlockNotReleased) : null;
    }

    /// <summary>
    /// Tor-only mode: the Windows firewall lets only Tor out, connected or not and also after a restart, until this switches it
    /// off again (#94). The system asks the user. A connection that stands leads nothing past Tor from then on. Null: it is done.
    /// </summary>
    public async Task<Reason?> SetTorOnlyAsync(bool isOn, CancellationToken cancel)
    {
        try
        {
            // The firewall knows programs by their path, so they have to be in their place.
            using var place = isOn ? await _parts.PrepareFiles(cancel).ConfigureAwait(false) : null;
            return await _parts.Tunnel.Host.SetTorOnlyAsync(isOn, place is null ? [] : _parts.Tunnel.Programs(place.Folders), cancel).ConfigureAwait(false);
        }
        catch (ReasonException error)
        {
            return error.Reason;
        }
        finally
        {
            _commands.Writer.TryWrite(new Command.TorOnly(_parts.Tunnel.Host.Look().TorOnly));
        }
    }

    /// <summary>
    /// Puts the system proxy back where an OnionHop that is gone has left it, or where this one could not, and looks whether a
    /// tunnel or a block has been left. Once at the start of the program. Asks for no rights. A connection waits for it.
    /// </summary>
    public async Task CleanUpAsync()
    {
        try
        {
            await SendAsync(done => new Command.CleanUp(done)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The program is ending, and the end has cleaned up.
        }
    }

    /// <summary>
    /// The button for <see cref="Snapshot.CleanUpNeeded"/>. Also undoes what is left of a tunnel, for which the system asks the
    /// user, but only if there is something. Does nothing while a connection stands. Null: everything is as before.
    /// </summary>
    public async Task<Reason?> RepairAsync()
    {
        await CleanUpAsync().ConfigureAwait(false);
        if (Current.RepairNeeded || Current.HasBlock)
        {
            try
            {
                if (await SendAsync<Reason?>(done => new Command.Repair(done)).ConfigureAwait(false) is { } problem) return problem;
            }
            catch (ObjectDisposedException)
            {
                // The program is ending. What is left then waits for the next start.
                return new Reason(ReasonCode.Canceled);
            }

            // The helper knows nothing of the proxy, so what is wrong with that one is still open.
            await CleanUpAsync().ConfigureAwait(false);
        }

        return Current.CleanUpNeeded ? new Reason(ReasonCode.NotUndone, "The proxy of the system") : null;
    }

    /// <summary>The user ends OnionHop, so this also lifts the block.</summary>
    public ValueTask DisposeAsync() => EndAsync(leavesBlock: false);

    /// <param name="leavesBlock">
    /// A command line ends by itself when its connection has failed. Nobody has said then that programs may go out past Tor
    /// (3.8.3), so the block of that connection stays.
    /// </param>
    public async ValueTask EndAsync(bool leavesBlock)
    {
        try
        {
            await SendAsync(done => new Command.Disconnect(done, ForGood: true, leavesBlock)).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // Somebody else was faster. The loop below ends when that is done.
        }

        await _loop.ConfigureAwait(false);
        _parts.Tunnel.Host.Happened -= Hear;
    }

    private Task SendAsync(Func<TaskCompletionSource, Command> command)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException.ThrowIf(!_commands.Writer.TryWrite(command(done)), this);
        return done.Task;
    }

    private Task<T> SendAsync<T>(Func<TaskCompletionSource<T>, Command> command)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ObjectDisposedException.ThrowIf(!_commands.Writer.TryWrite(command(done)), this);
        return done.Task;
    }

    private async Task LoopAsync()
    {
        await foreach (var command in _commands.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (command is Command.Ended) await WorkIsOverAsync().ConfigureAwait(false);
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

    /// <summary>To tell its end was the last act of the work, so this does not keep the loop waiting.</summary>
    private async Task WorkIsOverAsync()
    {
        try
        {
            await Task.WhenAll(_work, _cancel).ConfigureAwait(false);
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
                else if (TakesWishes) _click = new Click(PassOn(connect.Request), connect.Request);
                else _next = connect.Request;

                // A repair can stand at the question for the rights for minutes, and the click counts more.
                if (_stop is not null && _run is null) _cancel = _stop.CancelAsync();
                connect.Taken.SetResult(true);
                break;

            case Command.Apply apply:
                if (_next is not null) _next = apply.Request;
                if (_click is not null) _click = _click with { Request = apply.Request };
                if (TakesWishes) Ask(new RunEvent.Change(Allowed(apply.Request, apply.Answer.Task), apply.Answer), apply.Answer.Task, why => apply.Answer.TrySetResult(why));
                else apply.Answer.SetResult(null);
                break;

            case Command.NewRoute route:
                if (TakesWishes) Ask(new RunEvent.NewRoute(route.App, route.Answer), route.Answer.Task, _ => route.Answer.TrySetResult(new NewRouteResult.NotConnected()));
                else route.Answer.SetResult(new NewRouteResult.NotConnected());
                break;

            case Command.LookAgain look:
                if (TakesWishes) _run!.Post(new RunEvent.LookAgain());
                look.Heard.SetResult();
                break;

            case Command.FindEngine find:
                find.Found.SetResult(Current.State is ConnectionState.Connected ? _run?.Engine : null);
                break;

            case Command.CleanUp cleanUp:
                // A connection has cleaned up by itself, or does so at its end.
                if (_run is not null || _closing) cleanUp.Done.SetResult();
                else _waitingForCleanUp.Add(cleanUp.Done);
                if (_stop is null && !_closing) Begin(stop => TidyAsync("system proxy", () => RestoreSystemProxyAsync(stop)));
                break;

            case Command.Repair repair when _stop is not null || _closing:
                repair.Answer.SetResult(new Reason(ReasonCode.NotUndone, _run is null ? "It is being put back just now" : "Not while a connection stands"));
                break;

            case Command.Repair repair:
                Begin(stop => UndoLeftoversAsync(repair.Answer, stop));
                break;

            case Command.Disconnect disconnect:
                _next = null;
                _closing |= disconnect.ForGood;
                _waitingForTheEnd.Add(disconnect.Gone);
                if (disconnect.LeavesBlock && _stop is null) Rest(new ConnectionState.Off());
                else Stop();
                break;

            case Command.News news:
                // What the run did before it heard of the stop must not bring back an old state.
                var next = news.Change(Current);
                Show(Current.State is ConnectionState.Disconnecting ? next with { State = Current.State } : next);
                break;

            // A run hears of its block itself, in the order of its steps.
            case Command.Helper(var state):
                if (_run is null) Show(Current.WithBlock(state.Blocking, state.BlocksOnlyApps));
                TakeTorOnly(state.TorOnly);
                break;

            case Command.TorOnly(var now):
                TakeTorOnly(now);
                break;

            case Command.Ended(var end):
                Finish(end);
                break;
        }
    }

    /// <returns>Null as its result: the run follows it.</returns>
    private Task<Reason?> PassOn(ConnectionRequest request)
    {
        var taken = new TaskCompletionSource<Reason?>();
        _run!.Post(new RunEvent.Change(Allowed(request, taken.Task), taken));
        return taken.Task;
    }

    /// <summary>
    /// With Tor-only mode nothing is led past Tor. The firewall lets the tunnel program out, so it would take the rest out with it.
    /// </summary>
    private ConnectionRequest Allowed(ConnectionRequest wish, Task<Reason?> answer)
    {
        TakeAnswer();
        _asked = new Click(answer, wish);
        return Current.TorOnly == TorOnlyState.Off ? wish : wish.WithoutDirect();
    }

    private void TakeAnswer()
    {
        if (_asked is { Taken: { IsCompletedSuccessfully: true, Result: null } }) _followed = _asked.Request;
    }

    /// <summary>Another program can switch it on or off too, also in the middle of a connection.</summary>
    private void TakeTorOnly(TorOnlyState now)
    {
        if (now == Current.TorOnly) return;
        Show(Current with { TorOnly = now });
        TakeAnswer();
        if (TakesWishes && _followed is { } wish) PassOn(wish);
    }

    private void Ask(RunEvent question, Task answer, Action<Reason> giveUp)
    {
        _questions.RemoveAll(asked => asked.Answer.IsCompleted);
        _questions.Add((answer, giveUp));
        _run!.Post(question);
    }

    private void Stop()
    {
        if (_stop is not null)
        {
            if (_stop.IsCancellationRequested) return;
            if (_run is not null) Show(Current with { State = new ConnectionState.Disconnecting() });

            // Not on the loop: whatever hears the cancel goes on at once, and an undo can block.
            _cancel = _stop.CancelAsync();
        }
        else if (Current.HasBlock)
        {
            // A connection has failed and left the block, so that nothing got out until now.
            Show(Current with { State = new ConnectionState.Disconnecting() });
            Begin(_ => TidyAsync("block", ReleaseBlockAsync));
        }
        else
        {
            Rest(new ConnectionState.Off());
        }
    }

    private void Finish(RunEnd end)
    {
        var (run, byUser) = (_run, _run is null || _stop!.IsCancellationRequested);
        _stop!.Dispose();
        (_stop, _run) = (null, null);
        foreach (var question in _questions) question.GiveUp(end.Reason);
        _questions.Clear();
        if (!byUser && _click is { Taken.IsCompleted: false }) _next ??= _click.Request;
        _click = null;
        _parts.Log(run is null ? "Cleaned up" : $"Connection over: {end.Reason}");
        Show(Current with { CleanUpNeeded = Current.CleanUpNeeded || !end.Clean });
        if (run is not null && byUser && Current.HasBlock)
        {
            // The run was being undone after a failure, which leaves the block, when the user came.
            Begin(_ => TidyAsync("block", ReleaseBlockAsync));
            return;
        }

        // A helper that was ended by force may not have come to say that its block stands.
        if (run is not null) Show(With(_parts.Tunnel.Host.Look(), isOurs: Current.Coverage is Coverage.SomeApps or Coverage.WholeComputer));
        Rest(byUser ? new ConnectionState.Off() : new ConnectionState.Failed(FailureReport.Of(end.Reason)));

        // Last, or whoever connects now takes the end of the clean up for the end of the new connection.
        foreach (var done in _waitingForCleanUp) done.SetResult();
        _waitingForCleanUp.Clear();
    }

    private void Start(ConnectionRequest request)
    {
        Show(With(_parts.Tunnel.Host.Look()));
        request = Allowed(request, Task.FromResult<Reason?>(null));
        Show(AtRest() with { State = new ConnectionState.Preparing(PrepareStep.Files), Coverage = request.Coverage });
        var run = new ConnectionRun(request, _parts, Tell, isBlocked: Current.HasBlock);
        _run = run;
        Begin(run.RunAsync);
    }

    private void Begin(Func<CancellationToken, Task<RunEnd>> work)
    {
        _stop = new CancellationTokenSource();
        _cancel = Task.CompletedTask;
        var stop = _stop.Token;

        // On a thread of its own, so that a step that blocks cannot keep the loop from hearing a cancel.
        _work = Task.Run(async () => _commands.Writer.TryWrite(new Command.Ended(await work(stop).ConfigureAwait(false))), CancellationToken.None);
    }

    private void Hear(HelperEvent said)
    {
        if (said is HelperEvent.StateChanged(var state)) _commands.Writer.TryWrite(new Command.Helper(state));
    }

    private void Tell(Func<Snapshot, Snapshot> change) => _commands.Writer.TryWrite(new Command.News(change));

    /// <summary>Puts one thing back while there is no connection.</summary>
    private async Task<RunEnd> TidyAsync(string what, Func<Task> undo)
    {
        var steps = new UndoStack(_parts.Log);
        steps.Push(what, undo);
        return new RunEnd(new Reason(ReasonCode.Canceled), await steps.RunAsync().ConfigureAwait(false));
    }

    private async Task RestoreSystemProxyAsync(CancellationToken stop)
    {
        try
        {
            await _parts.SystemProxy.RestoreAsync().ConfigureAwait(false);
            Tell(now => now with { SystemProxyOn = false, CleanUpNeeded = now.RepairNeeded });
        }
        finally
        {
            var seen = await EarlierSession.LookAsync(_parts.Tunnel.Host, _parts.Time, stop).ConfigureAwait(false);
            Tell(_ => With(seen));
        }
    }

    /// <summary>What an earlier OnionHop has left. A block stays until the user lifts it, and Home has the button for that.</summary>
    /// <param name="seen">What everybody can see.</param>
    /// <param name="isOurs">There was a helper of our own, whose process can still be listed.</param>
    private Snapshot With(HelperTraces seen, bool isOurs = false) => (seen.IsBlocked && (isOurs || !seen.IsAtWork) && !Current.HasBlock ? Current.WithBlock(BlockState.On, seen.BlocksOnlyApps) : Current) with
    {
        RepairNeeded = Current.RepairNeeded || seen.NeedsRepair,
        CleanUpNeeded = Current.CleanUpNeeded || seen.NeedsRepair,
        TorOnly = seen.TorOnly,
    };

    /// <summary>The helper of this app or a new one undoes what is left of any tunnel.</summary>
    private async Task<RunEnd> UndoLeftoversAsync(TaskCompletionSource<Reason?> answer, CancellationToken stop)
    {
        Reason? problem;
        try
        {
            problem = await _parts.Tunnel.Host.RepairAsync(stop).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            problem = stop.IsCancellationRequested ? new Reason(ReasonCode.Canceled) : Step.ReasonFor(error, ReasonCode.HelperTooSlow);
        }

        Tell(now => problem is not null ? now with { CleanUpNeeded = true } : now.WithBlock(BlockState.Off, onlyApps: false) with
        {
            RepairNeeded = false,
            CleanUpNeeded = now.SystemProxyOn,
        });

        // Behind it, so that whoever gets the answer already sees what has changed.
        Tell(now =>
        {
            answer.SetResult(problem);
            return now;
        });
        return new RunEnd(new Reason(ReasonCode.Canceled), Clean: problem is null);
    }

    private async Task ReleaseBlockAsync()
    {
        if (await _parts.Tunnel.Host.ReleaseBlockAsync().ConfigureAwait(false) is { } problem) throw new ReasonException(problem);
        Tell(now => now.WithBlock(BlockState.Off, onlyApps: false) with { CleanUpNeeded = now.SystemProxyOn || now.RepairNeeded });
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

    /// <summary>What could not be put back stays true after the end, and the block stays until the user takes it away.</summary>
    private Snapshot AtRest() => Snapshot.Off with
    {
        SystemProxyOn = Current.SystemProxyOn,
        TrafficBlocked = Current.TrafficBlocked,
        CleanUpNeeded = Current.CleanUpNeeded,
        RepairNeeded = Current.RepairNeeded,
        BlocksOnlyApps = Current.BlocksOnlyApps,
        TorOnly = Current.TorOnly,
        Notices = Current.Notices & (ConnectionNotices.BlockDamaged | ConnectionNotices.BlockWasDamaged),
    };

    private void Show(Snapshot next)
    {
        next = next with { Version = Current.Version };
        if (next == Current) return;

        next = next with { Version = next.Version + 1 };

        // The processor may put off a plain write until it has read who listens. Somebody who begins to listen just then and
        // looks at Current would still see the old one, and never hear of this one.
        Interlocked.Exchange(ref _current, next);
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
        public sealed record Connect(ConnectionRequest Request, TaskCompletionSource<bool> Taken) : Command;

        public sealed record Apply(ConnectionRequest Request, TaskCompletionSource<Reason?> Answer) : Command;

        public sealed record NewRoute(AppMatcher? App, TaskCompletionSource<NewRouteResult> Answer) : Command;

        public sealed record LookAgain(TaskCompletionSource Heard) : Command;

        public sealed record FindEngine(TaskCompletionSource<ITorSession?> Found) : Command;

        public sealed record Disconnect(TaskCompletionSource Gone, bool ForGood, bool LeavesBlock = false) : Command;

        public sealed record CleanUp(TaskCompletionSource Done) : Command;

        public sealed record Repair(TaskCompletionSource<Reason?> Answer) : Command;

        public sealed record Helper(HelperState State) : Command;

        public sealed record TorOnly(TorOnlyState Now) : Command;

        public sealed record News(Func<Snapshot, Snapshot> Change) : Command;

        public sealed record Ended(RunEnd End) : Command;
    }
}
