using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Fakes;

/// <summary>
/// A helper that needs no rights. Every answer is null, which means that it worked, unless the test sets another one. Like
/// the real one it says each new state before it answers.
/// </summary>
internal sealed class FakeTunnelHost(CallLog calls) : ITunnelHost
{
    private HelperState _state = new(TunnelState.Off, BlockState.Off, TorOnly: false);
    public event Action<HelperEvent>? Happened;

    public Reason? AnswerToPermission { get; set; }

    public Reason? AnswerToStart { get; set; }

    public Reason? AnswerToRelease { get; set; }

    /// <summary>Runs inside every call that can be cancelled, with its name in the log.</summary>
    public Func<string, CancellationToken, Task> OnCall { get; set; } = (_, _) => Task.CompletedTask;

    public List<RoutingPlan> Plans { get; } = [];

    public void Say(HelperEvent happened)
    {
        if (happened is HelperEvent.StateChanged(var state)) _state = state;
        Happened?.Invoke(happened);
    }

    public async Task<Reason?> AskPermissionAsync(CancellationToken cancel)
    {
        await Answer("ask for rights", null, cancel);
        return AnswerToPermission;
    }

    public async Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel)
    {
        Plans.Add(plan);
        var blocking = block ? BlockState.On : _state.Blocking;
        Enter(TunnelState.Starting, blocking);
        var answer = await Answer(block ? "start tunnel with block" : "start tunnel", AnswerToStart, cancel);
        Enter(answer is null ? TunnelState.Running : TunnelState.Off, blocking);
        return answer;
    }

    public Task<Reason?> StopAsync(bool keepBlock)
    {
        Enter(TunnelState.Off, keepBlock ? _state.Blocking : BlockState.Off);
        return Answer(keepBlock ? "stop tunnel, keep block" : "stop tunnel", null);
    }

    public Task<Reason?> ReleaseBlockAsync()
    {
        if (AnswerToRelease is null) Enter(_state.Tunnel, BlockState.Off);
        return Answer("release block", AnswerToRelease);
    }

    public Task<Reason?> TellTorReadyAsync(bool ready) => Answer(ready ? "Tor is ready" : "Tor is not ready", null);

    public ValueTask DisposeAsync()
    {
        calls.Add("helper is gone");
        return ValueTask.CompletedTask;
    }

    private void Enter(TunnelState tunnel, BlockState blocking)
    {
        var next = _state with { Tunnel = tunnel, Blocking = blocking };
        if (next != _state) Say(new HelperEvent.StateChanged(next));
    }

    private async Task<Reason?> Answer(string call, Reason? answer, CancellationToken cancel = default)
    {
        calls.Add(call);
        if (cancel.CanBeCanceled) await OnCall(call, cancel);
        return answer;
    }
}
