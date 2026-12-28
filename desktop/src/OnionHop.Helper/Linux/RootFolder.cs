using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// Whether nobody but root can change what lies in a folder. That goes for all folders above it too: whoever can rename one of
/// them can put another one in its place.
/// </summary>
[SupportedOSPlatform("linux")]
internal static class RootFolder
{
    private const UnixFileMode OfAnybody = UnixFileMode.OtherWrite;

    /// <summary>Null: only root.</summary>
    public static string? ProblemOf(string path) => ProblemOf(path, LinuxFileStatus.Of);

    internal static string? ProblemOf(string path, Func<string, LinuxFileStatus> look)
    {
        foreach (var folder in WithParents(path))
        {
            var (owner, group, mode) = look(folder);
            if (owner != 0) return $"{folder} does not belong to root.";
            if (mode.HasFlag(OfAnybody) || (group != 0 && mode.HasFlag(UnixFileMode.GroupWrite))) return $"Others than root can write into {folder}.";
        }

        return null;
    }

    /// <summary>The path itself first.</summary>
    public static IEnumerable<string> WithParents(string path)
    {
        for (var folder = path; folder is not null; folder = Path.GetDirectoryName(folder)) yield return folder;
    }
}
