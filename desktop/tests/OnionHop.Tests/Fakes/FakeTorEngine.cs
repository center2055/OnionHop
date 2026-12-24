using System.Threading.Channels;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;

namespace OnionHop.Tests.Fakes;

/// <summary>An engine without a program. Each session does by itself what the script says; the rest is up to the test.</summary>
internal sealed class FakeTorEngine(CallLog calls) : ITorEngine
{
    public TorEngineKind Kind { get; init; } = TorEngineKind.Classic;

    public EngineCapabilities Can { get; init; } = ~EngineCapabilities.None;

    /// <summary>Runs inside the start. Waits for a slow start, throws for one that fails.</summary>
    public Func<CancellationToken, Task> OnStart { get; set; } = _ => Task.CompletedTask;

    /// <summary>Runs inside the end of a session.</summary>
    public Func<Task> OnStop { get; set; } = () => Task.CompletedTask;

    public Action<FakeTorSession> Script { get; set; } = session => session.Report(100);

    public List<EngineStart> Starts { get; } = [];

    public FakeTorSession Session { get; private set; } = null!;

    public async Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel)
    {
        Starts.Add(start);
        calls.Add("start Tor");
        await OnStart(cancel);
        Session = new FakeTorSession(calls, OnStop);
        Script(Session);
        return Session;
    }
}

internal sealed class FakeTorSession(CallLog calls, Func<Task> onStop) : ITorSession
{
    private readonly Channel<BootstrapProgress> _progress = Channel.CreateUnbounded<BootstrapProgress>();
    private readonly TaskCompletionSource<Reason> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IAsyncEnumerable<BootstrapProgress> Progress => _progress.Reader.ReadAllAsync();

    public Task<Reason> Exited => _exited.Task;

    /// <summary>What a change of the exit answers. Null: it works.</summary>
    public Reason? AnswerToChangeOfExit { get; set; }

    public void Report(int percent, ReasonCode? problem = null) =>
        _progress.Writer.TryWrite(new BootstrapProgress(percent, problem is { } code ? new Reason(code) : null));

    /// <summary>The program ends by itself.</summary>
    public void Exit(ReasonCode reason)
    {
        _exited.TrySetResult(new Reason(reason));
        _progress.Writer.TryComplete();
    }

    public Task<Reason?> ChangeExitAsync(RelayPin? wanted, CancellationToken cancel)
    {
        calls.Add($"change exit to {wanted}");
        return Task.FromResult(AnswerToChangeOfExit);
    }

    public async ValueTask DisposeAsync()
    {
        calls.Add("stop Tor");
        await onStop();
        Exit(ReasonCode.EngineStopped);
        calls.Add("Tor is gone");
    }
}
