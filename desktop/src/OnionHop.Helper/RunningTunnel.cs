using OnionHop.Tunnel.SingBox;

namespace OnionHop.Helper;

/// <summary>One start of the tunnel program.</summary>
internal sealed class RunningTunnel(ICoreProcess process, CoreLines lines, TorReadySwitch torReady) : IDisposable
{
    public ICoreProcess Process { get; } = process;

    public CoreLines Lines { get; } = lines;

    public TorReadySwitch TorReady { get; } = torReady;

    /// <summary>Its end is wanted, so nobody has to hear of it.</summary>
    public bool IsStopping { get; private set; }

    /// <summary>Reports an end that nobody wanted.</summary>
    public Task Watch { get; set; } = Task.CompletedTask;

    public async Task StopAsync(TimeSpan limit, TimeProvider time)
    {
        IsStopping = true;
        try
        {
            Process.Kill();
            await Process.Ended.WaitAsync(limit, time).ConfigureAwait(false);
            await Watch.ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The clean-up tries once more and says so if it is still there.
        }
    }

    public void Dispose() => Process.Dispose();
}
