using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Storage;
using OnionHop.Platform;

namespace OnionHop.Cli;

/// <summary>The connection of this process, and where its bridges come from.</summary>
internal sealed record OpenConnection(
    ConnectionService Service,
    BridgeSupply Supply,
    // When the service is gone.
    Func<ValueTask> CloseAsync)
{
    /// <summary>With the real Tor on this computer. Nothing starts before somebody connects.</summary>
    public static OpenConnection OfThisComputer(bool isPreview, UserData data, Action<string> log)
    {
        var computer = new ThisComputer(AppContext.BaseDirectory, isPreview, TimeProvider.System, log);
        var supply = new BridgeSupply(computer.Parts, data);
        var helper = TunnelHost.OfThisComputer(TimeProvider.System);
        return new OpenConnection(new ConnectionService(computer.Parts, data, supply, helper), supply, async () =>
        {
            await helper.DisposeAsync();
            await supply.DisposeAsync();
            computer.Dispose();
        });
    }
}
