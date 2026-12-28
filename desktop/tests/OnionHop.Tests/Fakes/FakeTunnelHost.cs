using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Fakes;

/// <summary>
/// A helper that needs no rights. Every answer is null, which means that it worked, unless the test sets another one. Like
/// the real one it says each new state before it answers, and it carries out one command after the other.
/// </summary>
internal sealed class FakeTunnelHost(CallLog calls) : ITunnelHost
{
    private HelperState _state = new(TunnelState.Off, BlockState.Off, BlocksOnlyApps: false, TorOnly: TorOnlyState.Off);
    private Reason? _whyGone;

    /// <summary>Done unless the helper is just starting its program again.</summary>
    private TaskCompletionSource _isFree = Done();

    public event Action<HelperEvent>? Happened;

    public event Action<Reason>? Lost;

    public bool HasListeners => Happened is not null;

    public bool IsBlocking => _state.Blocking == BlockState.On;

    public Reason? AnswerToPermission { get; set; }

    public Reason? AnswerToStart { get; set; }

    public Reason? AnswerToRelease { get; set; }

    public Reason? AnswerToRepair { get; set; }

    /// <summary>Runs inside every call that can be cancelled, with its name in the log.</summary>
    public Func<string, CancellationToken, Task> OnCall { get; set; } = (_, _) => Task.CompletedTask;

    public List<RoutingPlan> Plans { get; } = [];

    /// <summary>What an earlier helper has left on the computer.</summary>
    public bool HasLeft { get; set; }

    public bool HasLeftovers() => HasLeft;

    /// <summary>The helper itself ends. Whatever it is told gets this answer then, until the user lets another one start.</summary>
    public void Lose(Reason why)
    {
        (_whyGone, _state) = (why, _state with { Tunnel = TunnelState.Off });
        _isFree.TrySetResult();
        Lost?.Invoke(why);
    }

    public void Say(HelperEvent happened)
    {
        if (happened is HelperEvent.CoreExited && _state.Tunnel == TunnelState.Running) _isFree = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (happened is HelperEvent.StateChanged(var state)) _state = state;
        Happened?.Invoke(happened);
        if (happened is HelperEvent.StateChanged { State.Tunnel: TunnelState.Running or TunnelState.Off }) _isFree.TrySetResult();
    }

    public async Task<Reason?> AskPermissionAsync(CancellationToken cancel)
    {
        await Answer("ask for rights", null, cancel);
        if (AnswerToPermission is null) Greet();
        return AnswerToPermission;
    }

    public async Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel)
    {
        Plans.Add(plan);
        var blocking = block ? BlockState.On : _state.Blocking;
        Enter(TunnelState.Starting, blocking);
        Reason? answer;
        try
        {
            answer = await Answer(block ? "start tunnel with block" : "start tunnel", AnswerToStart, cancel);
        }
        catch (OperationCanceledException)
        {
            // The real one takes back what was begun.
            Enter(TunnelState.Off, blocking);
            throw;
        }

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

    public async Task<Reason?> TellTorReadyAsync(bool ready)
    {
        calls.Add(ready ? "Tor is ready" : "Tor is not ready");
        await _isFree.Task;
        return _whyGone;
    }

    public async Task<Reason?> RepairAsync(CancellationToken cancel) => await AskPermissionAsync(cancel) ?? await Answer("repair", AnswerToRepair, CancellationToken.None);

    public ValueTask DisposeAsync()
    {
        calls.Add("helper is gone");
        return ValueTask.CompletedTask;
    }

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource();
        done.SetResult();
        return done;
    }

    /// <summary>A new helper puts back what an earlier one has left.</summary>
    private void Greet()
    {
        (_whyGone, HasLeft) = (null, false);
        Happened?.Invoke(new HelperEvent.Welcome(HelperConnection.Protocol, "code", _state, new Leftovers(false, false, false, false)));
    }

    private void Enter(TunnelState tunnel, BlockState blocking)
    {
        var next = _state with { Tunnel = tunnel, Blocking = blocking };
        if (_whyGone is null && next != _state) Say(new HelperEvent.StateChanged(next));
    }

    private async Task<Reason?> Answer(string call, Reason? answer, CancellationToken cancel = default)
    {
        calls.Add(call);
        if (cancel.CanBeCanceled) await OnCall(call, cancel);
        return _whyGone ?? answer;
    }
}
