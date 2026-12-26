using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Fakes;

/// <summary>A helper that needs no rights. Every answer is null, which means that it worked, unless the test sets another one.</summary>
internal sealed class FakeTunnelHost(CallLog calls) : ITunnelHost
{
    public event Action<HelperEvent>? Happened;

    public event Action<Reason>? Lost;

    public Reason? AnswerToPermission { get; set; }

    public Reason? AnswerToStart { get; set; }

    public Reason? AnswerToRelease { get; set; }

    public List<RoutingPlan> Plans { get; } = [];

    public void Say(HelperEvent happened) => Happened?.Invoke(happened);

    public void Lose(Reason reason) => Lost?.Invoke(reason);

    public Task<Reason?> AskPermissionAsync(CancellationToken cancel) => Answer("ask for rights", AnswerToPermission);

    public Task<Reason?> StartAsync(RoutingPlan plan, bool block, CancellationToken cancel)
    {
        Plans.Add(plan);
        return Answer(block ? "start tunnel with block" : "start tunnel", AnswerToStart);
    }

    public Task<Reason?> StopAsync(bool keepBlock) => Answer(keepBlock ? "stop tunnel, keep block" : "stop tunnel", null);

    public Task<Reason?> ReleaseBlockAsync() => Answer("release block", AnswerToRelease);

    public Task<Reason?> TellTorReadyAsync(bool ready) => Answer(ready ? "Tor is ready" : "Tor is not ready", null);

    public Task<Reason?> RepairAsync(CancellationToken cancel) => Answer("repair", null);

    public ValueTask DisposeAsync()
    {
        calls.Add("helper is gone");
        return ValueTask.CompletedTask;
    }

    private Task<Reason?> Answer(string call, Reason? answer)
    {
        calls.Add(call);
        return Task.FromResult(answer);
    }
}
