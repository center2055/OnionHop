using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Core.Covering;

/// <summary>
/// Undoes what an OnionHop that is gone has left on this computer. For the uninstaller and the command line, which have no
/// connection of their own then. Null as an answer means that nothing is left.
/// </summary>
public static class EarlierSession
{
    /// <summary>The proxy of the system, a tunnel and a block. The system asks the user only if one of the last two is there.</summary>
    public static async Task<Reason?> UndoAsync(ISystemProxy proxy, ITunnelHost helper, CancellationToken cancel)
    {
        Reason? problem = null;
        try
        {
            await proxy.RestoreAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The rest counts more, so it comes all the same.
            problem = new Reason(ReasonCode.NotUndone, "The proxy of the system");
        }

        return helper.Look() is { NeedsRepair: true } or { IsBlocked: true } ? await helper.RepairAsync(cancel).ConfigureAwait(false) ?? problem : problem;
    }

    /// <summary>Without OnionHop nobody could switch the mode off any more, and only its Tor would get out (#94).</summary>
    public static async Task<Reason?> EndTorOnlyAsync(ITunnelHost helper, CancellationToken cancel) =>
        helper.Look().TorOnly == TorOnlyState.Off ? null : await helper.SetTorOnlyAsync(isOn: false, [], cancel).ConfigureAwait(false);
}
