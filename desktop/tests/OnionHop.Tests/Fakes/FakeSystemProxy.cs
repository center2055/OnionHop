using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Fakes;

internal sealed class FakeSystemProxy(CallLog calls) : ISystemProxy
{
    public ProxyState State { get; set; } = new(null, null, null);

    /// <summary>Runs before the change. An answer other than null refuses it.</summary>
    public Func<CancellationToken, Task<Reason?>> OnSet { get; set; } = _ => Task.FromResult<Reason?>(null);

    public Func<Task> OnRestore { get; set; } = () => Task.CompletedTask;

    public Task<ProxyState> ReadAsync(CancellationToken cancel) => Task.FromResult(State);

    public async Task<Reason?> SetAsync(LocalPorts ports, bool socksOnly, CancellationToken cancel)
    {
        calls.Add($"set proxy to {ports.Socks}{(socksOnly ? ", SOCKS only" : "")}");
        return await OnSet(cancel);
    }

    public async Task RestoreAsync()
    {
        calls.Add("restore proxy");
        await OnRestore();
        calls.Add("proxy is as before");
    }
}
