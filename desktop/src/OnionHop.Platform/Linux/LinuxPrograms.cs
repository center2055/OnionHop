using System.Runtime.Versioning;
using OnionHop.Core.Computer;

namespace OnionHop.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static class LinuxPrograms
{
    private const string Deleted = " (deleted)";

    /// <summary>Here lie the parts of the system itself. What people start from here stands in the menu.</summary>
    private static readonly string[] OfTheSystem = ["/usr/bin/", "/bin/", "/usr/sbin/", "/sbin/", "/usr/libexec/", "/usr/lib/systemd/"];

    /// <summary>
    /// What the user has running, by the path under which the kernel knows it. A program that was updated meanwhile still runs
    /// under its old path, and that of a Flatpak only exists for the program itself.
    /// </summary>
    public static IEnumerable<SeenProgram> Running() => Directory.EnumerateDirectories("/proc")
        .Where(folder => Path.GetFileName(folder).All(char.IsAsciiDigit)).Select(PathOf).OfType<string>()
        .Where(path => !OfTheSystem.Any(folder => path.StartsWith(folder, StringComparison.Ordinal))).Distinct()
        .Select(path => new SeenProgram(null, path));

    /// <summary>Null: it belongs to somebody else, is a part of the kernel or has ended.</summary>
    private static string? PathOf(string process)
    {
        try
        {
            var path = new FileInfo(Path.Combine(process, "exe")).LinkTarget;
            return path?.EndsWith(Deleted, StringComparison.Ordinal) == true ? path[..^Deleted.Length] : path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
