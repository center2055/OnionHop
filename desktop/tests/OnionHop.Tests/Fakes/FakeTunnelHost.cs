using System.Collections.Immutable;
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
    private bool _isThere;

    /// <summary>Done unless the helper is just starting its program again.</summary>
    private TaskCompletionSource _isFree = Done();

    public event Action<HelperEvent>? Happened;

    public event Action<Reason>? Lost;

    /// <summary>The service always listens, and a run only while it goes on.</summary>
    public int Listeners => Happened?.GetInvocationList().Length ?? 0;

    public bool IsBlocking => _state.Blocking == BlockState.On;

    public bool IsRunning => _state.Tunnel == TunnelState.Running;

    public Reason? AnswerToPermission { get; set; }

    public Reason? AnswerToStart { get; set; }

    public Reason? AnswerToRelease { get; set; }

    public Reason? AnswerToRepair { get; set; }

    public Reason? AnswerToTorOnly { get; set; }

    /// <summary>Runs inside every call that can be cancelled, with its name in the log.</summary>
    public Func<string, CancellationToken, Task> OnCall { get; set; } = (_, _) => Task.CompletedTask;

    public List<RoutingPlan> Plans { get; } = [];

    /// <summary>It is ended by force when its block has just come up, and nobody has heard of that yet.</summary>
    public bool DiesBeforeItSpeaks { get; set; }

    /// <summary>What an earlier helper has left of its tunnel on the computer.</summary>
    public bool HasLeft { get; set; }

    /// <summary>The rules of an OnionHop 3 that has crashed.</summary>
    public bool HasOldVersionLeft { get; set; }

    /// <summary>The helper of another OnionHop runs, and what is left can be its own.</summary>
    public bool HasOther { get; set; }

    /// <summary>Whether the block has ever been away since the last time a tunnel was started with it.</summary>
    public bool WasOpen { get; private set; }

    /// <summary>The programs of the Tor-only mode.</summary>
    public ImmutableArray<string> TorOnlyPrograms { get; private set; } = [];

    public HelperTraces Look() => _isThere
        ? HelperTraces.None with { TorOnly = _state.TorOnly, HasOldVersionLeft = HasOldVersionLeft }
        : new(HasLeft, _state.Blocking != BlockState.Off, _state is { BlocksOnlyApps: true, Blocking: not BlockState.Off }, _state.TorOnly) { IsAtWork = HasOther, HasOldVersionLeft = HasOldVersionLeft };

    /// <summary>An OnionHop before this one was killed while its block stood.</summary>
    public void LeaveBlock(bool onlyApps = false) => _state = _state with { Blocking = BlockState.On, BlocksOnlyApps = onlyApps };

    /// <summary>The computer was started anew.</summary>
    public void LoseBlock() => _state = _state with { Blocking = BlockState.Off };

    /// <summary>Somebody else switches it, such as 3.13 or the command line.</summary>
    public void Switch(TorOnlyState mode)
    {
        if (_isThere) Say(new HelperEvent.StateChanged(_state with { TorOnly = mode }));
        else _state = _state with { TorOnly = mode };
    }

    public async Task<Reason?> SetTorOnlyAsync(bool isOn, ImmutableArray<string> programs, CancellationToken cancel)
    {
        if (await AskPermissionAsync(cancel) is { } refusal) return refusal;
        TorOnlyPrograms = programs;
        if (AnswerToTorOnly is null) Say(new HelperEvent.StateChanged(_state with { TorOnly = isOn ? TorOnlyState.On : TorOnlyState.Off }));
        return await Answer(isOn ? "Tor-only on" : "Tor-only off", AnswerToTorOnly, CancellationToken.None);
    }

    /// <summary>The helper itself ends. Whatever it is told gets this answer then, until the user lets another one start.</summary>
    public void Lose(Reason why)
    {
        (_whyGone, _state, _isThere) = (why, _state with { Tunnel = TunnelState.Off }, false);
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
        if (DiesBeforeItSpeaks)
        {
            LeaveBlock();
            Lose(new Reason(ReasonCode.TunnelStopped, "The helper has ended."));
            return _whyGone;
        }

        var blocking = block ? BlockState.On : _state.Blocking;
        _state = _state with { BlocksOnlyApps = plan.Default != TrafficPath.Tor };
        if (_state.Blocking == BlockState.Off) WasOpen = false;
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
        var problem = AnswerToRelease ?? (_isThere || _whyGone is not null || _state.Blocking == BlockState.Off ? null : new Reason(ReasonCode.BlockNotReleased, "There is no helper."));
        if (problem is null) Enter(_state.Tunnel, BlockState.Off);
        return Answer("release block", problem);
    }

    public async Task<Reason?> TellTorReadyAsync(bool ready)
    {
        calls.Add(ready ? "Tor is ready" : "Tor is not ready");
        await _isFree.Task;
        return _whyGone;
    }

    public async Task<Reason?> RepairAsync(bool ofOldVersion, CancellationToken cancel)
    {
        if (await AskPermissionAsync(cancel) is { } refused) return refused;
        if (ofOldVersion && AnswerToRepair is null) HasOldVersionLeft = false;
        return await Answer(ofOldVersion ? "repair, also OnionHop 3" : "repair", AnswerToRepair, CancellationToken.None);
    }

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
        (_whyGone, HasLeft, _isThere) = (null, false, true);
        Happened?.Invoke(new HelperEvent.Welcome(HelperConnection.Protocol, "code", _state, new Leftovers(false, false)));
    }

    private void Enter(TunnelState tunnel, BlockState blocking)
    {
        WasOpen |= blocking == BlockState.Off;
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
