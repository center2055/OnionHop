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
    /// <summary>Longer than a helper needs to end after its app was killed.</summary>
    internal static readonly TimeSpan EndOfHelper = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan TimeBetweenLooks = TimeSpan.FromMilliseconds(200);

    /// <summary>The proxy of the system, a tunnel and a block. The system asks the user only if one of the last two is there.</summary>
    /// <param name="proxy">The proxy of the system.</param>
    /// <param name="helper">One of its own, which has not been asked for anything yet.</param>
    /// <param name="time">The clock.</param>
    /// <param name="sparesOthers">A connection in another window is no problem. Otherwise the answer says that it stands.</param>
    /// <param name="sparesOldVersion">What an OnionHop 3 has left stays. A preview lives beside it and leaves everything of it alone.</param>
    /// <param name="cancel">Ends the question for rights.</param>
    public static async Task<Reason?> UndoAsync(ISystemProxy proxy, ITunnelHost helper, TimeProvider time, bool sparesOthers, bool sparesOldVersion, CancellationToken cancel)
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

        // The helper of an app that was killed a moment ago goes by itself and leaves its block. One that stays has a connection,
        // and for that one nobody has to type a password: a second helper may not touch it.
        var (began, seen) = (time.GetTimestamp(), helper.Look());
        while (seen is { IsBlocked: true, IsAtWork: true })
        {
            if (time.GetElapsedTime(began) > EndOfHelper) return problem ?? (sparesOthers ? null : new Reason(ReasonCode.NotUndone, "Another OnionHop on this computer has a tunnel."));
            await Task.Delay(TimeBetweenLooks, time, cancel).ConfigureAwait(false);
            seen = helper.Look();
        }

        var ofOldVersion = seen.HasOldVersionLeft && !sparesOldVersion;
        return seen.NeedsRepair || seen.IsBlocked || ofOldVersion ? await helper.RepairAsync(ofOldVersion, cancel).ConfigureAwait(false) ?? problem : problem;
    }

    /// <summary>Without OnionHop nobody could switch the mode off any more, and only its Tor would get out (#94).</summary>
    public static async Task<Reason?> EndTorOnlyAsync(ITunnelHost helper, CancellationToken cancel) =>
        helper.Look().TorOnly == TorOnlyState.Off ? null : await helper.SetTorOnlyAsync(isOn: false, [], cancel).ConfigureAwait(false);
}
