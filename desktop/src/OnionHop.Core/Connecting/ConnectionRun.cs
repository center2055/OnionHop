using OnionHop.Core.Engines;

namespace OnionHop.Core.Connecting;

/// <summary>Why a run ended, and whether everything it changed is undone.</summary>
internal sealed record RunEnd(Reason Reason, bool Clean);

/// <summary>
/// One connection from the click until it is over and undone. It does not write the state: it tells the loop of
/// <see cref="ConnectionService"/> what to change.
/// </summary>
internal sealed class ConnectionRun(ConnectionRequest request, ConnectionParts parts, Action<Func<Snapshot, Snapshot>> tell)
{
    /// <summary>Nothing speaks against the direct way here, so it gets the time that a slow network needs.</summary>
    private static readonly TimeSpan TimeForDirect = TimeSpan.FromSeconds(90);

    private readonly UndoStack _undo = new(parts.Log);
    private readonly long _started = parts.Time.GetTimestamp();
    private ITorSession? _session;
    private Attempt _attempt = new(
        Number: 1, Way.Direct, AttemptOrigin.General, parts.Time.GetUtcNow(), TimeSpan.Zero, Percent: 0, BootstrapStage.NotStarted,
        BridgesOffered: 0, BridgesAnswered: 0, TransportFailures: 0, AttemptResult.Running, Reason: null);

    /// <summary>Never fails. The token is the user's wish to stop and nothing else.</summary>
    public async Task<RunEnd> RunAsync(CancellationToken stop)
    {
        Reason reason;
        try
        {
            reason = await ConnectAndStayAsync(stop).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            reason = ReasonFor(error, stop);
        }

        // Only the user cancels. A step that says so has mistaken something else for it (#65).
        if (reason.Code == ReasonCode.Canceled && !stop.IsCancellationRequested) reason = new Reason(ReasonCode.Internal, "Canceled by nobody");

        if (_attempt.Result == AttemptResult.Running)
        {
            var result = reason.Code == ReasonCode.Canceled ? AttemptResult.Canceled : AttemptResult.Failed;
            Tell(_attempt with { Result = result, Reason = reason });
        }

        tell(now => now with { State = new ConnectionState.Disconnecting() });
        return new RunEnd(reason, await _undo.RunAsync().ConfigureAwait(false));
    }

    /// <summary>Comes back only when the engine ends by itself. Everything else that ends a connection is thrown.</summary>
    private async Task<Reason> ConnectAndStayAsync(CancellationToken stop)
    {
        var session = await BootstrapAsync(stop).ConfigureAwait(false);
        var ports = new LocalPorts(request.Expert.SocksPort, Http: null, Shared: []);
        tell(now => now with { Ports = ports });

        Tell(_attempt, attempt => new ConnectionState.Checking(attempt));
        await DoAsync(cancel => parts.CheckTraffic(ports, cancel), ReasonCode.NoTraffic, session, stop).ConfigureAwait(false);
        Tell(_attempt with { Result = AttemptResult.Works });

        if (request.Coverage is Coverage.Browser browser)
        {
            // Noted before the change, because one that only half succeeds has to be undone as well.
            _undo.Push("system proxy", RestoreSystemProxyAsync);
            await DoAsync(cancel => parts.SystemProxy.SetAsync(ports, browser.SocksOnly, cancel), ReasonCode.SystemProxyNotSet, session, stop).ConfigureAwait(false);
            tell(now => now with { SystemProxyOn = true });
        }

        var connected = new ConnectionState.Connected(parts.Time.GetUtcNow(), _attempt.Way, Exit: null);
        tell(now => now with { State = connected });
        return await session.Exited.WaitAsync(stop).ConfigureAwait(false);
    }

    private async Task<ITorSession> BootstrapAsync(CancellationToken stop)
    {
        using var limit = new CancellationTokenSource(request.Expert.TimePerTry ?? TimeForDirect, parts.Time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop, limit.Token);
        Reason? problem = null;
        Tell(_attempt, Connecting);
        try
        {
            var start = new EngineStart(request.Expert.SocksPort, Bridges: [], request.Route, request.UpstreamProxy, Share: null, request.Expert.Tor);
            var session = await parts.Engine.StartAsync(start, over.Token).ConfigureAwait(false);
            _session = session;
            _undo.Push("Tor", () => session.DisposeAsync().AsTask());

            await foreach (var progress in session.Progress.WithCancellation(over.Token).ConfigureAwait(false))
            {
                problem = progress.Problem;
                var percent = Math.Max(_attempt.Percent, progress.Percent);
                Tell(_attempt with { Percent = percent, Reached = BootstrapStages.Of(percent) }, Connecting);
                if (percent >= 100) return session;
            }

            throw new ReasonException(await session.Exited.WaitAsync(over.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            // Our time limit or one inside the engine. Neither is a cancel by the user (#65).
            if (_session is null) throw new ReasonException(new Reason(ReasonCode.EngineStopped, "It did not start in time"));
            throw new ReasonException(problem ?? new Reason(_attempt.Reached.WhenStuck(), $"Stopped at {_attempt.Percent} percent"));
        }

        static ConnectionState Connecting(Attempt attempt) => new ConnectionState.Connecting(attempt, Planned: 1);
    }

    /// <summary>
    /// One step while the engine runs. If the engine dies the step ends at once, because by itself it would only run into
    /// its own time limit (#81). In every case the step is really over afterwards, so nothing it does can come after the undo.
    /// </summary>
    private static async Task DoAsync(Func<CancellationToken, Task<Reason?>> step, ReasonCode ifTooSlow, ITorSession session, CancellationToken stop)
    {
        using var over = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var work = StartedAsync();
        await Task.WhenAny((Task)work, session.Exited).ConfigureAwait(false);
        if (!work.IsCompleted) await over.CancelAsync().ConfigureAwait(false);

        Reason? problem;
        try
        {
            problem = await work.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            // A time limit inside the step is not a cancel by the user (#65).
            problem = new Reason(ifTooSlow, "It took too long");
        }

        // A step can go well on an engine that has just died. That is still the end, and ReasonFor knows why.
        if (problem is not null || session.Exited.IsCompleted) throw new ReasonException(problem ?? new Reason(ReasonCode.EngineStopped));

        // Not every step hears a cancel. The next one must not begin after it.
        stop.ThrowIfCancellationRequested();

        // So that a step that fails at once fails like all others.
        async Task<Reason?> StartedAsync() => await step(over.Token).ConfigureAwait(false);
    }

    private Reason ReasonFor(Exception error, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return new Reason(ReasonCode.Canceled);

        // Without the engine every step fails, so what the step says is not the reason.
        if (_session is { Exited: { IsCompletedSuccessfully: true } exited }) return exited.Result;
        return error is ReasonException known ? known.Reason : new Reason(ReasonCode.Internal, error.GetType().Name);
    }

    private async Task RestoreSystemProxyAsync()
    {
        await parts.SystemProxy.RestoreAsync().ConfigureAwait(false);
        tell(now => now with { SystemProxyOn = false });
    }

    /// <summary>The attempt stands in the list and mostly in the state too. They are always changed together.</summary>
    private void Tell(Attempt attempt, Func<Attempt, ConnectionState>? state = null)
    {
        attempt = attempt with { Elapsed = parts.Time.GetElapsedTime(_started) };
        _attempt = attempt;
        tell(now => now with { Attempts = [attempt], State = state?.Invoke(attempt) ?? now.State });
    }
}
