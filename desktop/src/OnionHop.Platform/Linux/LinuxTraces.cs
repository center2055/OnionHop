using OnionHop.Core.Computer;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Linux;

/// <summary>What a helper leaves when it is ended by force. Only root can ask the system, but everybody can see the notes of the helper.</summary>
internal static class LinuxTraces
{
    public static HelperTraces Look(LinuxFolders folders) => Look(folders, () => LinuxProcesses.HasOneNamed(LinuxFolders.HelperName, LinuxFolders.WatcherName));

    /// <param name="folders">Where the notes lie.</param>
    /// <param name="hasHelper">
    /// Then the journal belongs to a tunnel that stands, such as that of another user. A block is there all the same: the
    /// helper of an app that was killed a moment ago is still cleaning up, and its block stays.
    /// </param>
    internal static HelperTraces Look(LinuxFolders folders, Func<bool> hasHelper)
    {
        var (hasJournal, hasBlock) = (File.Exists(folders.Journal), File.Exists(folders.BlockNote));
        var isAtWork = (hasJournal || hasBlock) && hasHelper();
        return new(NeedsRepair: hasJournal && !isAtWork, IsBlocked: hasBlock, BlocksOnlyApps: false, TorOnlyState.Off) { IsAtWork = isAtWork };
    }
}
