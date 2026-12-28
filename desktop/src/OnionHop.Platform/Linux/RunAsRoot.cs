using System.Diagnostics;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Linux;

/// <summary>
/// A run as root in the home folder of somebody else, as after "sudo -E". What it writes there would be closed for its owner
/// afterwards (#89).
/// </summary>
public static class RunAsRoot
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>The engines get a folder of root then, because Tor refuses to work in one that belongs to another user.</summary>
    internal static string? DataFolder => OperatingSystem.IsLinux() && OwnerOfHome() is not null ? LinuxFolders.OfThisComputer.DataOfRoot : null;

    /// <summary>Gives a folder with all that is in it to the owner of the home folder. Does nothing in any other run.</summary>
    /// <param name="folder">With files that this run may have written.</param>
    public static void GiveBack(string folder)
    {
        if (!OperatingSystem.IsLinux() || OwnerOfHome() is not { } owner || LinuxFolders.ToolNamed("chown") is not { } tool) return;

        // Only what belongs to root, and a link itself instead of what it leads to. The folders above can be new too.
        var place = $"{owner.Owner}:{owner.Group}";
        foreach (var above in Above(folder, Home)) Run(tool, "--no-dereference", "--from=0", place, above);
        Run(tool, "--recursive", "--no-dereference", "--from=0", place, folder);
    }

    /// <summary>The folders between the home folder and this one. None if it lies somewhere else.</summary>
    internal static IEnumerable<string> Above(string folder, string home)
    {
        var parents = new List<string>();
        for (var above = Path.GetDirectoryName(folder); above is not null; above = Path.GetDirectoryName(above))
        {
            if (above == home) return parents;
            parents.Add(above);
        }

        return [];
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('/');

    /// <summary>Null: this is no root, or root is at home.</summary>
    private static LinuxFileStatus? OwnerOfHome()
    {
        if (!OperatingSystem.IsLinux() || !Environment.IsPrivilegedProcess || !Directory.Exists(Home)) return null;
        var status = LinuxFileStatus.Of(Home);
        return status.Owner == 0 ? null : status;
    }

    private static void Run(string tool, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(tool, arguments) { UseShellExecute = false });
        process!.WaitForExit(Limit);
    }
}
