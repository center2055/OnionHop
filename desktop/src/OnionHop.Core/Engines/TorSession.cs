using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading.Channels;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;
using OnionHop.Tunnel;

namespace OnionHop.Core.Engines;

/// <summary>A Tor that has started and listens to us, with what is needed to talk to it and to end it.</summary>
internal sealed record RunningTor(EngineStart Start, EngineParts Parts, EngineProcess Process, ControlConnection Control, EngineOutput Output, LineFilter Filter);

internal sealed class TorSession : ITorSession
{
    /// <summary>A real Tor is gone after 0.3 seconds. Two of these and the time for a kill are less than ten.</summary>
    private static readonly TimeSpan TimeToStop = TimeSpan.FromSeconds(3);

    /// <summary>From here on Tor has the list of relays.</summary>
    private const int ListIsLoaded = 50;

    private readonly RunningTor _tor;
    private readonly Func<string, bool> _hasExit;
    private readonly bool _withBridges;
    private readonly RelayFacts _relays;
    private readonly RouteReader _route = new();
    private readonly ConcurrentDictionary<string, int> _requests = new();
    private readonly Channel<BootstrapProgress> _progress = Channel.CreateUnbounded<BootstrapProgress>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource<Reason> _wantedEnd = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _over = new();
    private readonly Lock _lock = new();
    private BootstrapProgress _now = new(0);
    private NamedRoute? _named;
    private volatile RelayPin? _exit;
    private volatile bool _isPaused;
    private volatile bool _missesItsProgram;

    public TorSession(RunningTor tor, Func<string, bool> hasExit)
    {
        (_tor, _hasExit) = (tor, hasExit);
        _withBridges = !tor.Start.Bridges.IsEmpty;
        _exit = tor.Start.Route.Exit;
        _relays = new RelayFacts(tor.Control, tor.Parts.Time);
        Exited = LiveAsync();
        if (tor.Parts.Detail is not { } detail) return;
        detail.Changed += TellDetail;
        if (detail.Until is not null) TellDetail();
    }

    public IAsyncEnumerable<BootstrapProgress> Progress => _progress.Reader.ReadAllAsync();

    public Task<Reason> Exited { get; }

    public Task<Reason?> ChangeExitAsync(RelayPin? wanted, CancellationToken cancel) => TryAsync(async () =>
    {
        // Tor takes a country without exits without a word, and then nothing gets through any more.
        if (ClassicTorEngine.WhyNoExit(wanted, _hasExit) is { } none) return none;
        // Conflux goes off with the change, for the reason in TorrcWriter, and stays off until Tor starts again.
        var command = wanted is null ? "RESETCONF ExitNodes StrictNodes" : $"SETCONF ConfluxEnabled=0 ExitNodes={TorrcWriter.Relays(wanted)} StrictNodes=1";
        if (await _relays.WhyNotAsync(wanted, asExit: true, cancel).ConfigureAwait(false) is { } gone) return gone;

        // First, because Tor may have the list of relays before it answers. Then the new exit is checked and not the old one.
        var before = _exit;
        _exit = wanted;
        var refusal = await DoAsync(command, cancel).ConfigureAwait(false);
        if (refusal is not null) _exit = before;
        return refusal;
    });

    public async Task<Reason?> ChangeBridgesAsync(ImmutableArray<BridgeLine> bridges, CancellationToken cancel)
    {
        // Without a word Tor would go on without bridges, and that shows it to the network.
        if (bridges.IsEmpty || !_withBridges) return new Reason(ReasonCode.NoBridges, "Tor was started for the other way");
        if (TransportPrograms.WhyNot(bridges, _tor.Parts.Folders, Systems.Current) is { } reason) return reason;
        var forSnowflake = !TransportPrograms.HasSnowflake(_tor.Start) && TransportPrograms.HasSnowflake(_tor.Start with { Bridges = bridges });
        // The torrc has the login as either Tor itself or the bridge program needs it.
        var forLogin = _tor.Start.UpstreamProxy?.User is { Length: > 0 } && TransportPrograms.AreNeeded(bridges) != TransportPrograms.AreNeeded(_tor.Start.Bridges);
        if (forSnowflake || forLogin) return new Reason(ReasonCode.UpstreamProxyFailed, "Behind a proxy Tor has to start again for these bridges");

        _tor.Filter.Hide(bridges);
        return await DoAsync($"SETCONF {string.Join(' ', bridges.Select(bridge => $"Bridge={QuotedText.Write(bridge.Raw)}"))}", cancel).ConfigureAwait(false);
    }

    public Task<Reason?> TakeNewRouteAsync(CancellationToken cancel) => DoAsync("SIGNAL NEWNYM", cancel);

    public Task<Reason?> TakeNewRouteOfAsync(string login, CancellationToken cancel) => TryAsync(async () =>
    {
        const string key = "circuit-status";
        var answer = await _tor.Control.AskAsync($"GETINFO {key}", cancel).ConfigureAwait(false);
        foreach (var circuit in (answer.Value(key) ?? "").Split('\n').Select(ControlWords.Read).Where(words => words["SOCKS_PASSWORD"] == login))
        {
            // Always all: of a pair the other one can go on alone (measured). One that is not there any more is fine.
            await _tor.Control.AskAsync($"CLOSECIRCUIT {circuit.Plain[0]}", cancel).ConfigureAwait(false);
        }

        return null;
    });

    public Task<Reason?> SetNetworkAsync(bool enabled, CancellationToken cancel)
    {
        _isPaused = !enabled;
        // A pause ends the bridge program too, and Tor complains about that until it gets further again (measured).
        if (_isPaused) _missesItsProgram = true;
        return DoAsync($"SETCONF DisableNetwork={(enabled ? 0 : 1)}", cancel);
    }

    public async Task<RouteInfo> ReadRouteAsync(CancellationToken cancel)
    {
        var path = _route.Relays;
        if (_named is { } known && known.Relays == path) return known.Route;
        if (path is not [var first, .., var exit]) return RouteInfo.Unknown;
        try
        {
            // Of a bridge Tor knows as little as we want to tell.
            var firstHop = _withBridges ? null : await _relays.FindAsync(first, cancel).ConfigureAwait(false);
            var middle = path.Length > 2 ? await _relays.FindAsync(path[1], cancel).ConfigureAwait(false) : null;
            var route = new RouteInfo(RouteKnowledge.Known, firstHop, _withBridges, middle, await _relays.FindAsync(exit, cancel).ConfigureAwait(false));
            if (_withBridges) route = route.Through(first);
            _named = new NamedRoute(path, route);
            return route;
        }
        catch (Exception error) when (error is IOException or TimeoutException)
        {
            return RouteInfo.Unknown;
        }
    }

    public int? CountRequestsOf(string login) => _requests.GetValueOrDefault(login);

    public async Task<TrafficCount?> ReadTrafficAsync(CancellationToken cancel)
    {
        try
        {
            var answer = await _tor.Control.AskAsync("GETINFO traffic/read traffic/written", cancel).ConfigureAwait(false);
            return Number("traffic/read") is { } down && Number("traffic/written") is { } up ? new TrafficCount(down, up) : null;

            long? Number(string key) => long.TryParse(answer.Value(key), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
        }
        catch (Exception error) when (error is IOException or TimeoutException)
        {
            return null;
        }
    }

    public async Task<RelayList?> ReadRelaysAsync(CancellationToken cancel)
    {
        try
        {
            return await _relays.ReadAllAsync(cancel).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or TimeoutException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _wantedEnd.TrySetResult(new Reason(ReasonCode.EngineStopped, "OnionHop has ended it"));
        await Exited.ConfigureAwait(false);
    }

    /// <summary>The whole life. The only place that ends Tor, whoever wants it.</summary>
    private async Task<Reason> LiveAsync()
    {
        var events = FollowEventsAsync();
        var lines = FollowLinesAsync();

        // The events end with the control connection, and without that Tor ends too.
        await Task.WhenAny(_tor.Process.Exited, _wantedEnd.Task, events).ConfigureAwait(false);
        var wanted = !_tor.Process.Exited.IsCompleted && _wantedEnd.Task.IsCompleted;
        if (wanted) await HaltAsync().ConfigureAwait(false);
        await _tor.Process.WaitAsync(TimeToStop).ConfigureAwait(false);
        await _over.CancelAsync().ConfigureAwait(false);
        _tor.Parts.Detail?.Changed -= TellDetail;
        await _tor.Process.DisposeAsync().ConfigureAwait(false);
        await _tor.Control.DisposeAsync().ConfigureAwait(false);
        await Task.WhenAll(events, lines).ConfigureAwait(false);
        _progress.Writer.Complete();

        if (wanted) return await _wantedEnd.Task.ConfigureAwait(false);
        return _tor.Process.Exited.IsCompleted
            ? TorMessages.WhyEnded(_tor.Output.LastLines, await _tor.Process.Exited.ConfigureAwait(false))
            : new Reason(ReasonCode.EngineStopped, "Tor no longer answers");
    }

    /// <summary>What the torrc says about the log, and more than that for a while. If Tor does not take it, only the lines are missing.</summary>
    private void TellDetail() => _ = DoAsync($"SETCONF Log=\"{(_tor.Parts.Detail?.Until is null ? "notice" : "info")} stdout\"", _over.Token);

    /// <summary>The quick end. SHUTDOWN would do the same for a client.</summary>
    private Task<Reason?> HaltAsync() => TryAsync(async () =>
    {
        await _tor.Control.AskAsync("SIGNAL HALT", TimeToStop, CancellationToken.None).ConfigureAwait(false);
        return null;
    });

    private async Task FollowEventsAsync()
    {
        var pinsAreChecked = false;
        await foreach (var reply in _tor.Control.Events.ReadAllAsync().ConfigureAwait(false))
        {
            var words = ControlWords.Read(reply.Text);
            _route.Take(words);

            // Only those of the tunnel: other programs can give a new login for each page.
            if (words.Plain is ["STREAM", _, "NEW", ..] && words["SOCKS_USERNAME"] == TunnelLogins.User && words["SOCKS_PASSWORD"] is { } login) _requests.AddOrUpdate(login, 1, (_, count) => count + 1);
            if (TorMessages.Bootstrap(words) is not { } report) continue;

            if (report.Percent > _now.Percent && !_isPaused) _missesItsProgram = false;
            Tell(report.Percent, report.Problem is { } problem ? new Reason(problem.Code, _tor.Filter.Clean(problem.Detail ?? "")) : null);
            if (!_missesItsProgram && report.Problem is { Code: ReasonCode.TransportDidNotStart } missing) await EndWithoutTransportAsync(missing).ConfigureAwait(false);
            if (report.Percent < ListIsLoaded || pinsAreChecked) continue;
            pinsAreChecked = true;
            await CheckPinsAsync().ConfigureAwait(false);
        }
    }

    private async Task FollowLinesAsync()
    {
        try
        {
            await foreach (var line in _tor.Output.Lines.ReadAllAsync(_over.Token).ConfigureAwait(false))
            {
                if (TorMessages.ProblemIn(line, _withBridges) is not { } code) continue;
                var problem = new Reason(code, line);
                Tell(percent: 0, problem);
                if (TorMessages.SaysThatBridgeProgramIsGone(line)) await EndWithoutTransportAsync(problem).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Tor is gone.
        }
    }

    /// <summary>Tor waits forever for a bridge program that did not start, and there is only this one.</summary>
    private async Task EndWithoutTransportAsync(Reason problem)
    {
        if (problem.Code != ReasonCode.TransportDidNotStart) _wantedEnd.TrySetResult(problem);
        if (_wantedEnd.Task.IsCompleted) return;
        try
        {
            _wantedEnd.TrySetResult(await TransportPrograms.WhyFailedAsync(_tor.Parts.Folders, Systems.Current, _tor.Parts.Time, _over.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Tor has ended by itself.
        }
    }

    private async Task CheckPinsAsync()
    {
        var gone = await TryAsync(() => _relays.WhyNotAsync(_exit, asExit: true, _over.Token)).ConfigureAwait(false)
            ?? await TryAsync(() => _relays.WhyNotAsync(_tor.Start.Route.First, asExit: false, _over.Token)).ConfigureAwait(false);
        if (gone?.Code is ReasonCode.PinnedExitUnavailable or ReasonCode.PinnedFirstRelayUnavailable) _wantedEnd.TrySetResult(gone);
    }

    /// <summary>A complaint stays true until Tor gets further.</summary>
    private void Tell(int percent, Reason? problem)
    {
        lock (_lock)
        {
            var next = percent > _now.Percent ? new BootstrapProgress(percent, problem) : _now with { Problem = problem ?? _now.Problem };
            if (next == _now) return;
            _now = next;
            _progress.Writer.TryWrite(next);
        }
    }

    /// <summary>Kept, so that Tor is not asked the same thing every second.</summary>
    private sealed record NamedRoute(ImmutableArray<string> Relays, RouteInfo Route);

    private Task<Reason?> DoAsync(string command, CancellationToken cancel) => TryAsync(async () =>
    {
        var answer = await _tor.Control.AskAsync(command, cancel).ConfigureAwait(false);
        return answer.IsOk ? null : new Reason(ReasonCode.ConfigRefused, _tor.Filter.Clean(answer.Text));
    });

    /// <summary>Turns a refusal, or an end of Tor in the middle of a question, into a reason.</summary>
    private async Task<Reason?> TryAsync(Func<Task<Reason?>> step)
    {
        try
        {
            return await step().ConfigureAwait(false);
        }
        catch (ReasonException refusal)
        {
            return refusal.Reason;
        }
        catch (Exception error) when (error is IOException or TimeoutException || error is OperationCanceledException && _over.IsCancellationRequested)
        {
            return new Reason(ReasonCode.EngineStopped, "Tor does not answer");
        }
    }
}
