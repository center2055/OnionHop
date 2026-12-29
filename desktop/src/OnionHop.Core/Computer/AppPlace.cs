using System.Collections.Immutable;
using System.Text.RegularExpressions;
using OnionHop.Core.Runtime;
using OnionHop.Tunnel;

namespace OnionHop.Core.Computer;

/// <summary>
/// How a program that the user has chosen is found again. Many move to a file with another name or number at every update, so
/// one that has a folder of its own is found by that.
/// </summary>
/// <param name="system">Decides how paths look.</param>
/// <param name="homes">The folders in which every program has one of its own, such as "Program Files".</param>
/// <param name="updated">Here only programs that update themselves have one. They put a folder for each version into it.</param>
public sealed partial class AppPlace(SystemKind system, ImmutableArray<string> homes, string? updated = null)
{
    private const string OwnTorFolder = "TorBrowser";

    private readonly char _separator = SeparatorOf(system);
    private readonly StringComparison _case = system == SystemKind.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>It runs what others have written, so a rule for it counts for all of that.</summary>
    /// <param name="app">A rule for a whole folder does not depend on one program.</param>
    public static bool IsShared(AppMatcher app) => app.Kind is MatchKind.ExactPath or MatchKind.Name && Shared().IsMatch(LastOf(app.Value));

    /// <summary>What people would call it, as far as the rule says it.</summary>
    public static string NameOf(AppMatcher app) => app.Kind switch
    {
        // "Maker.Program_publisher", and often the maker has a number in front.
        MatchKind.StorePackage => app.Value.Split('_')[0].Split('.')[^1],
        MatchKind.AppFolder => FoldersOf(app.Value).LastOrDefault(folder => !IsPart(folder)) ?? app.Value,
        MatchKind.ExactPath or MatchKind.Name or MatchKind.MacBundle => WithoutEnding(LastOf(app.Value)),
        _ => app.Value,
    };

    /// <summary>The last part of a path, on every system.</summary>
    public static string LastOf(string path) => FoldersOf(path)[^1];

    /// <param name="program">The path of its file, without links and short names.</param>
    /// <param name="itsFolder">See <see cref="FolderWithOwnTor"/>. Null: the path alone decides.</param>
    public AppMatcher Of(string program, string? itsFolder = null)
    {
        switch (system)
        {
            case SystemKind.Windows when Package().Match(program) is { Success: true } package:
                return new AppMatcher(MatchKind.StorePackage, $"{package.Groups["name"].Value}_{package.Groups["publisher"].Value}");
            case SystemKind.Linux when Snap().Match(program) is { Success: true } snap:
                return new AppMatcher(MatchKind.Snap, snap.Groups["name"].Value);
            // An AppImage is unpacked to another folder at every start, so only its name stays.
            case SystemKind.Linux when AppImage().IsMatch(program):
                return new AppMatcher(MatchKind.Name, LastOf(program));
            case SystemKind.MacOS when Bundle().Match(program) is { Success: true } bundle:
                return new AppMatcher(MatchKind.MacBundle, bundle.Value.TrimEnd('/'));
            default:
                var folder = itsFolder is not null ? itsFolder : IsShared(new AppMatcher(MatchKind.ExactPath, program)) ? null : OwnFolderOf(program);
                return folder is null ? new AppMatcher(MatchKind.ExactPath, program) : new AppMatcher(MatchKind.AppFolder, folder);
        }
    }

    /// <summary>An app of the Microsoft Store or a snap, by the name of its package alone.</summary>
    public AppMatcher OfPackage(string name) => new(system == SystemKind.Windows ? MatchKind.StorePackage : MatchKind.Snap, name);

    /// <summary>
    /// Where Tor Browser and its like have their Tor, seen from the browser and from that Tor alike. Null: this program has none.
    /// </summary>
    /// <param name="program">The path of its file.</param>
    /// <param name="exists">Whether there is such a file.</param>
    public string? FolderWithOwnTor(string program, Func<string, bool> exists)
    {
        var inside = program.IndexOf($"{_separator}{OwnTorFolder}{_separator}Tor{_separator}", _case);
        if (inside >= 0) return program[..inside];
        var folder = ParentOf(program);
        return folder is not null && exists(string.Join(_separator, folder, OwnTorFolder, "Tor", system == SystemKind.Windows ? "tor.exe" : "tor")) ? folder : null;
    }

    /// <summary>
    /// The folder of a program that updates itself. Discord, Slack and many others have a small program in it that the menu
    /// shows, and a folder for each version with the one that really runs. OneDrive has its helpers there. So a rule for the
    /// one file in the menu would leave the traffic outside. Null: this is none of them.
    /// </summary>
    /// <param name="program">The path of its file.</param>
    /// <param name="exists">Whether there is such a file.</param>
    /// <param name="foldersIn">The names of the folders in a folder.</param>
    public string? FolderOfVersions(string program, Func<string, bool> exists, Func<string, IEnumerable<string>> foldersIn)
    {
        if (updated is null || !IsBelow(program, updated) || IsForAll(program, updated)) return null;
        for (var folder = ParentOf(program); folder is not null && IsBelow(folder, updated); folder = ParentOf(folder))
        {
            if (exists($"{folder}{_separator}Update.exe") || foldersIn(folder).Any(name => VersionFolder().IsMatch(name))) return folder;
        }

        return null;
    }

    /// <summary>Whether a program lies in this folder or in one below it.</summary>
    public bool IsBelow(string program, string folder) => program.StartsWith(folder.TrimEnd(_separator) + _separator, _case);

    private static char SeparatorOf(SystemKind system) => system == SystemKind.Windows ? '\\' : '/';

    private static string[] FoldersOf(string path) => path.TrimEnd('\\', '/').Split('\\', '/');

    private static string WithoutEnding(string file) =>
        file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;

    /// <summary>A folder that only divides a program into parts, or that has another name after every update.</summary>
    private static bool IsPart(string folder) => VersionFolder().IsMatch(folder) || Part().IsMatch(folder);

    private string? OwnFolderOf(string program)
    {
        var (folder, hasVersion) = (ParentOf(program), false);
        while (folder is not null && LastOf(folder) is var last && IsPart(last))
        {
            hasVersion |= VersionFolder().IsMatch(last);
            folder = ParentOf(folder);
        }

        if (folder is null) return null;
        var home = homes.FirstOrDefault(home => IsBelow(folder, home)) ?? (hasVersion && updated is not null && IsBelow(folder, updated) ? updated : null);
        return home is null || IsForAll(folder, home) ? null : folder;
    }

    /// <summary>What lies here belongs to many programs.</summary>
    private bool IsForAll(string path, string home) => ForAll().IsMatch(path[(home.TrimEnd(_separator).Length + 1)..]);

    private string? ParentOf(string path) => path.LastIndexOf(_separator) is > 0 and var end ? path[..end] : null;

    [GeneratedRegex(@"\\WindowsApps\\(?<name>[a-z0-9.-]+)_[^\\_]*_[^\\_]*_[^\\_]*_(?<publisher>[a-z0-9]{13})\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Package();

    [GeneratedRegex("^(/var/lib/snapd)?/snap/(?<name>[a-z0-9_-]+)/[^/]+/")]
    private static partial Regex Snap();

    [GeneratedRegex("^/tmp/(\\.mount_|appimage_extracted_)[^/]+/")]
    private static partial Regex AppImage();

    [GeneratedRegex("^.*?\\.app/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bundle();

    [GeneratedRegex(@"^((app-|v)?\d+(\.\d+)+|version-[0-9a-f]{16}|current)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionFolder();

    [GeneratedRegex(@"^(s?bin|lib|lib64|libexec|x64|x86|win-?x?64|win-?(x86|32)|application|program|app|browser|resources|share|extra|versions)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Part();

    [GeneratedRegex(@"^(Common Files|WindowsApps|Temp|SquirrelTemp|systemd|jvm|[^/\\]+-linux-[a-z0-9]+)(?=[/\\]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForAll();

    [GeneratedRegex(
        @"^(pythonw?|java|javaw|node|ruby|perl|php|dotnet|electron|bash|dash|sh|zsh|fish|cmd|powershell|pwsh|wscript|cscript|rundll32|svchost|curl)[\d.]*(\.exe)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shared();
}
