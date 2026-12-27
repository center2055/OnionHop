using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;

namespace OnionHop.Tests.Fakes;

internal sealed class FakeSystemProxy(CallLog calls) : ISystemProxy
{
    private ProxyState? _before;

    /// <summary>What the system says. Null: it has no such setting.</summary>
    public ProxyState? State { get; set; } = new(null, null, null);

    /// <summary>Runs before the change. An answer other than null refuses it.</summary>
    public Func<CancellationToken, Task<Reason?>> OnSet { get; set; } = _ => Task.FromResult<Reason?>(null);

    public Func<Task> OnRestore { get; set; } = () => Task.CompletedTask;

    public Func<Task> OnRead { get; set; } = () => Task.CompletedTask;

    public async Task<ProxyState?> ReadAsync(CancellationToken cancel)
    {
        await OnRead();
        return State;
    }

    public async Task<Reason?> SetAsync(LocalPorts ports, bool socksOnly, CancellationToken cancel)
    {
        calls.Add($"set proxy to {ports.Socks}{(socksOnly ? ", SOCKS only" : "")}");
        if (await OnSet(cancel) is { } refused) return refused;
        _before ??= State;
        State = SystemProxyGuard.Own(ports, socksOnly);
        return null;
    }

    /// <summary>Whether the system searches the network for a proxy by itself, as a fresh Windows does.</summary>
    public bool Searches { get; private set; } = true;

    public Reason? AnswerToStopSearch { get; set; }

    public Task<Reason?> StopSearchAsync(CancellationToken cancel)
    {
        calls.Add("stop search for a proxy");
        if (AnswerToStopSearch is null) Searches = false;
        return Task.FromResult(AnswerToStopSearch);
    }

    public async Task RestoreAsync()
    {
        calls.Add("restore proxy");
        await OnRestore();
        if (State is not null) State = _before ?? new ProxyState(null, null, null);
        (_before, Searches) = (null, true);
        calls.Add("proxy is as before");
    }
}
