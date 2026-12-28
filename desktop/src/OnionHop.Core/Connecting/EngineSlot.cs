using OnionHop.Core.Engines;

namespace OnionHop.Core.Connecting;

/// <summary>
/// The place for the one engine of a connection. Whoever pauses or ends it finds it here, whichever try it belongs to, and a
/// pause also counts for an engine that starts during it.
/// </summary>
internal sealed class EngineSlot
{
    private static readonly TimeSpan ShortPause = TimeSpan.FromSeconds(0.5);

    private readonly Lock _lock = new();
    private ITorSession? _session;
    private bool _isPaused;

    public ITorSession? Session
    {
        get
        {
            lock (_lock) return _session;
        }
    }

    private bool IsPaused
    {
        get
        {
            lock (_lock) return _isPaused;
        }
    }

    /// <summary>Ends the last one first: both need the same port and the same data.</summary>
    /// <exception cref="ReasonException">It did not start.</exception>
    public async Task<ITorSession> StartAsync(ITorEngine engine, EngineStart start, CancellationToken cancel)
    {
        await StopAsync().ConfigureAwait(false);
        var session = await engine.StartAsync(start, cancel).ConfigureAwait(false);
        lock (_lock) _session = session;
        if (IsPaused) await TellAsync(session, cancel).ConfigureAwait(false);
        return session;
    }

    /// <summary>Done when the program is gone.</summary>
    public async Task StopAsync()
    {
        var session = Session;
        if (session is null) return;
        await session.DisposeAsync().ConfigureAwait(false);
        lock (_lock)
        {
            if (_session == session) _session = null;
        }
    }

    /// <summary>
    /// Without the tunnel nothing gets out, and an engine that goes on trying gives up on relay after relay and can need
    /// minutes afterwards. One that cannot pause goes on.
    /// </summary>
    public Task PauseAsync()
    {
        lock (_lock) _isPaused = true;
        return SetNetworkAsync(enabled: false);
    }

    /// <summary>Does nothing if there is no pause.</summary>
    public Task GoOnAsync()
    {
        lock (_lock)
        {
            if (!_isPaused) return Task.CompletedTask;
            _isPaused = false;
        }

        return SetNetworkAsync(enabled: true);
    }

    /// <summary>Off and on for a moment, so that the engine forgets what it holds against its relays.</summary>
    public async Task PushAsync(TimeProvider time, CancellationToken cancel)
    {
        await SetNetworkAsync(enabled: false).ConfigureAwait(false);
        await Task.Delay(ShortPause, time, cancel).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!IsPaused && Session is { } session) await TellAsync(session, CancellationToken.None).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Says to an engine what counts now. That can change while the word is on its way, and then the engine must not stay with
    /// the older one: it would be paused beside a tunnel that stands.
    /// </summary>
    private async Task TellAsync(ITorSession session, CancellationToken cancel)
    {
        bool isPaused;
        do
        {
            isPaused = IsPaused;
            await session.SetNetworkAsync(enabled: !isPaused, cancel).ConfigureAwait(false);
        }
        while (IsPaused != isPaused);
    }

    private Task SetNetworkAsync(bool enabled) => Session?.SetNetworkAsync(enabled, CancellationToken.None) ?? Task.CompletedTask;
}
