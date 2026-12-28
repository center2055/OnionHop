using OnionHop.Tunnel;

namespace OnionHop.Platform.Linux;

/// <summary>What a helper leaves when it is ended by force. Only root can ask the system, but everybody can see the notes of the helper.</summary>
internal static class LinuxLeftovers
{
    // While one of them is at work the notes belong to a tunnel that stands, such as that of another user.
    public static bool AreThere(LinuxFolders folders) =>
        (File.Exists(folders.Journal) || File.Exists(folders.BlockNote)) && !LinuxProcesses.HasOneNamed(LinuxFolders.HelperName, LinuxFolders.WatcherName);
}
