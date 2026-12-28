using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPrograms : IPrograms
{
    private const int LongestPath = 32_768;

    /// <summary>Where Windows puts the programs of its store. People can move them to another drive.</summary>
    private static IReadOnlyList<string> StoreFolders { get; } = [@"Program Files\WindowsApps", "WindowsApps"];

    /// <summary>What a link leads to is another folder, and nobody has chosen that.</summary>
    private static EnumerationOptions Deep => new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    public string NameService => Path.Combine(Environment.SystemDirectory, "svchost.exe");

    public IEnumerable<string> Running()
    {
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (PathOf(process.Id) is { } path) yield return path;
            }
        }
    }

    public IEnumerable<string> Inside(AppMatcher folder) => folder.Kind switch
    {
        MatchKind.AppFolder when ShortForm.IsOnThisComputer(folder.Value) => ProgramsIn(folder.Value),
        MatchKind.StorePackage => PackageFolders(folder.Value).SelectMany(ProgramsIn),
        _ => [],
    };

    public IReadOnlyList<string> FilterNames(string path) => ProgramName.AllOf(path);

    private static IEnumerable<string> ProgramsIn(string folder) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.exe", Deep) : [];

    /// <summary>Between the name of the package and its publisher stand version and processor.</summary>
    private static IEnumerable<string> PackageFolders(string familyName)
    {
        var parts = familyName.Split('_');
        return
            from drive in DriveInfo.GetDrives()
            where drive is { DriveType: DriveType.Fixed, IsReady: true }
            from store in StoreFolders
            let folder = Path.Combine(drive.Name, store)
            where Directory.Exists(folder)
            from package in Directory.EnumerateDirectories(folder, $"{parts[0]}_*_{parts[1]}")
            select package;
    }

    /// <summary>Null: it has just ended, or it belongs to Windows itself.</summary>
    private static unsafe string? PathOf(int id)
    {
        using var process = Native.OpenProcess(Native.AskForLittle, inherit: false, id);
        if (process.IsInvalid) return null;
        var text = new char[LongestPath];
        var length = text.Length;
        fixed (char* first = text)
        {
            return Native.QueryFullProcessImageName(process, 0, first, &length) ? new string(first, 0, length) : null;
        }
    }
}
