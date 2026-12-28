using System.Collections.Immutable;
using System.Threading.Channels;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Relays;

namespace OnionHop.Tests.Fakes;

/// <summary>An engine without a program. Each session does by itself what the script says; the rest is up to the test.</summary>
internal sealed class FakeTorEngine(CallLog calls) : ITorEngine
{
    private readonly TaskCompletionSource _followed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TorEngineKind Kind { get; init; } = TorEngineKind.Classic;

    public EngineCapabilities Can { get; init; } = ~EngineCapabilities.None;

    /// <summary>Runs inside the start. Waits for a slow start, throws for one that fails.</summary>
    public Func<CancellationToken, Task> OnStart { get; set; } = _ => Task.CompletedTask;

    /// <summary>Runs inside the end of a session.</summary>
    public Func<Task> OnStop { get; set; } = () => Task.CompletedTask;

    public Action<FakeTorSession> Script { get; set; } = session => session.Report(100);

    public List<EngineStart> Starts { get; } = [];

    public FakeTorSession Session { get; private set; } = null!;

    /// <summary>Done when somebody listens to the first session. From then on its time counts.</summary>
    public Task Followed => _followed.Task;

    public async Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel)
    {
        Starts.Add(start);
        calls.Add("start Tor");
        await OnStart(cancel);
        Session = new FakeTorSession(calls, OnStop, () => _followed.TrySetResult());
        Script(Session);
        return Session;
    }
}

internal sealed class FakeTorSession(CallLog calls, Func<Task> onStop, Action onFollowed) : ITorSession
{
    private readonly Channel<BootstrapProgress> _progress = Channel.CreateUnbounded<BootstrapProgress>();
    private readonly TaskCompletionSource<Reason> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IAsyncEnumerable<BootstrapProgress> Progress
    {
        get
        {
            onFollowed();
            return _progress.Reader.ReadAllAsync();
        }
    }

    public Task<Reason> Exited => _exited.Task;

    /// <summary>What a change of the exit answers. Null: it works.</summary>
    public Reason? AnswerToChangeOfExit { get; set; }

    /// <summary>The same for other bridges, a new route and the pause.</summary>
    public Reason? AnswerToOtherChanges { get; set; }

    /// <summary>Runs inside every question that can be cancelled.</summary>
    public Func<CancellationToken, Task> OnQuestion { get; set; } = _ => Task.CompletedTask;

    /// <summary>Runs before Tor tells its relays.</summary>
    public Func<CancellationToken, Task> OnReadRoute { get; set; } = _ => Task.CompletedTask;

    public RouteInfo Route { get; set; } = RouteInfo.Unknown;

    /// <summary>How often somebody has asked with this login.</summary>
    public Func<string, int?> OnCount { get; set; } = _ => 0;

    public TrafficCount? Traffic { get; set; } = new(0, 0);

    public RelayList? Relays { get; set; }

    public void Report(int percent, ReasonCode? problem = null) =>
        _progress.Writer.TryWrite(new BootstrapProgress(percent, problem is { } code ? new Reason(code) : null));

    /// <summary>The program ends by itself.</summary>
    public void Exit(ReasonCode reason)
    {
        _exited.TrySetResult(new Reason(reason));
        _progress.Writer.TryComplete();
    }

    public Task<Reason?> ChangeExitAsync(RelayPin? wanted, CancellationToken cancel) => ChangeAsync($"change exit to {wanted}", AnswerToChangeOfExit, cancel);

    public Task<Reason?> ChangeBridgesAsync(ImmutableArray<BridgeLine> bridges, CancellationToken cancel) => ChangeAsync($"take {bridges.Length} other bridges", AnswerToOtherChanges, cancel);

    public Task<Reason?> TakeNewRouteAsync(CancellationToken cancel) => ChangeAsync("take a new route", AnswerToOtherChanges, cancel);

    public Task<Reason?> TakeNewRouteOfAsync(string login, CancellationToken cancel) => ChangeAsync($"take a new route for {login}", AnswerToOtherChanges, cancel);

    public Task<Reason?> SetNetworkAsync(bool enabled, CancellationToken cancel) => ChangeAsync(enabled ? "let Tor go on" : "pause Tor", AnswerToOtherChanges, cancel);

    public async Task<RouteInfo> ReadRouteAsync(CancellationToken cancel)
    {
        await OnReadRoute(cancel);
        return Route;
    }

    public int? CountRequestsOf(string login) => OnCount(login);

    public Task<TrafficCount?> ReadTrafficAsync(CancellationToken cancel) => Task.FromResult(Traffic);

    public Task<RelayList?> ReadRelaysAsync(CancellationToken cancel) => Task.FromResult(Relays);

    public async ValueTask DisposeAsync()
    {
        calls.Add("stop Tor");
        await onStop();
        Exit(ReasonCode.EngineStopped);
        calls.Add("Tor is gone");
    }

    private async Task<Reason?> ChangeAsync(string what, Reason? answer, CancellationToken cancel)
    {
        calls.Add(what);
        await OnQuestion(cancel);
        return answer;
    }
}
