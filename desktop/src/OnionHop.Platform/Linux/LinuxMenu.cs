using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using OnionHop.Core.Computer;
using OnionHop.Tunnel;

namespace OnionHop.Platform.Linux;

/// <summary>
/// The programs in the menu of the desktop. An entry often starts a script, and a rule for that would fit nothing. So each one
/// is followed to the program that will really run, and one that leads nowhere is left out: it can be chosen while it runs.
/// </summary>
/// <param name="place">How a program is found again. A script is only as good as the folder that it shares with its program.</param>
/// <param name="root">Usually "/".</param>
[SupportedOSPlatform("linux")]
internal sealed partial class LinuxMenu(AppPlace place, string root = "/")
{
    private const string FlatpakFiles = "current/active/files";
    private const int MostLetters = 16 * 1024;

    private static readonly string[] ProgramFolders = ["/usr/local/bin", "/usr/bin", "/bin", "/usr/games"];

    /// <summary>Those of the user first, because they stand for those of the system with the same name.</summary>
    public static IReadOnlyList<string> Folders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var own = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } set ? set : Path.Combine(home, ".local/share");
        var system = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } list ? list.Split(':', StringSplitOptions.RemoveEmptyEntries) : ["/usr/local/share", "/usr/share"];
        return [.. new[] { own }.Concat(system).Concat([Path.Combine(own, "flatpak/exports/share"), "/var/lib/flatpak/exports/share", "/var/lib/snapd/desktop"])
            .Select(folder => Path.Combine(folder.TrimEnd('/'), "applications")).Distinct()];
    }

    public IReadOnlyList<SeenProgram> Read(IReadOnlyList<string> folders)
    {
        var names = new HashSet<string>();
        var programs = new List<SeenProgram>();
        foreach (var file in folders.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, "*.desktop")))
        {
            if (!names.Add(Path.GetFileName(file)) || TextOf(file) is not { } text) continue;
            if (ReadEntry(text, Path.GetDirectoryName(file)!) is { } program) programs.Add(program);
        }

        return programs;
    }

    private SeenProgram? ReadEntry(string text, string folder)
    {
        var lines = text.Split('\n').Select(line => line.Trim()).SkipWhile(line => line != "[Desktop Entry]").Skip(1).TakeWhile(line => !line.StartsWith('['))
            .Select(line => line.Split('=', 2)).Where(parts => parts.Length == 2).DistinctBy(parts => parts[0].Trim()).ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());
        if (lines.GetValueOrDefault("Type") != "Application" || lines.GetValueOrDefault("NoDisplay") == "true" || lines.GetValueOrDefault("Hidden") == "true") return null;
        if (lines.GetValueOrDefault("Name") is not { Length: > 0 } name || lines.GetValueOrDefault("Exec") is not { } command) return null;

        string[] words = [.. Word().Matches(command).Select(match => match.Value.Trim('"')).SkipWhile(word => word is "env" or "/usr/bin/env" || Variable().IsMatch(word))];
        if (words.Length == 0) return null;
        if (lines.GetValueOrDefault("X-SnapInstanceName") is { } snap) return new SeenProgram(name, null, snap);
        if (SnapStart().Match(words[0]) is { Success: true } start) return new SeenProgram(name, null, start.Groups["name"].Value);
        var program = Path.GetFileName(words[0]) == "flatpak" ? InFlatpak(words, folder) : Follow(OnPath(words[0]), "", "");
        return program is null ? null : new SeenProgram(name, program);
    }

    /// <summary>The program sees its files under /app, wherever they lie on the disk.</summary>
    private string? InFlatpak(string[] words, string folder)
    {
        var command = words.FirstOrDefault(word => word.StartsWith("--command=", StringComparison.Ordinal))?["--command=".Length..];
        var app = words.Skip(1).FirstOrDefault(word => word[0] != '-' && word != "run");
        if (command is null || app is null) return null;
        var files = Path.GetFullPath(Path.Combine(folder, "../../../app", app, FlatpakFiles));
        return Follow(command[0] == '/' ? command : $"/app/bin/{command}", "/app", files);
    }

    /// <param name="path">As the program itself would see it.</param>
    /// <param name="inside">Only in a Flatpak: this folder of it…</param>
    /// <param name="onDisk">…lies here.</param>
    private string? Follow(string? path, string inside, string onDisk)
    {
        for (var steps = 0; path is not null && steps < 8; steps++)
        {
            var file = inside.Length > 0 && path.StartsWith(inside + '/', StringComparison.Ordinal) ? onDisk + path[inside.Length..] : root.TrimEnd('/') + path;
            try
            {
                if (new FileInfo(file).LinkTarget is { } link)
                {
                    path = Path.GetFullPath(link, Path.GetDirectoryName(path)!);
                    continue;
                }

                // Also a folder on the way can be a link, and the kernel never names one.
                if (inside.Length == 0 && root == "/") path = LinuxFile.RealPath(path);
                if (ProgramFile.IsProgram(file)) return path;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            // "/opt/google/chrome/google-chrome" is a script too, but it starts the program beside it.
            if (LastRun().Matches(TextOf(file) ?? "") is { Count: > 0 } runs) path = runs[^1].Groups["path"].Value;
            else return place.Of(path).Kind == MatchKind.AppFolder && HasProgramBeside(file) ? path : null;
        }

        return null;
    }

    private static bool HasProgramBeside(string script)
    {
        var folder = Path.GetDirectoryName(script)!;
        return Directory.EnumerateFiles(folder).Any(file => file != script && !Path.GetFileName(file).Contains(".so", StringComparison.Ordinal) && IsProgram(file));
    }

    private static bool IsProgram(string file)
    {
        try
        {
            return ProgramFile.IsProgram(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private string? OnPath(string command)
    {
        if (command[0] == '/') return command;
        return ProgramFolders.Select(folder => $"{folder}/{command}").FirstOrDefault(path => File.Exists(root.TrimEnd('/') + path));
    }

    private static string? TextOf(string file)
    {
        try
        {
            using var reader = new StreamReader(file);
            var letters = new char[MostLetters];
            return new string(letters, 0, reader.ReadBlock(letters));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [GeneratedRegex("\"[^\"]*\"|[^\\s\"]+")]
    private static partial Regex Word();

    [GeneratedRegex("^[A-Za-z_]+=")]
    private static partial Regex Variable();

    [GeneratedRegex("^(/var/lib/snapd)?/snap/bin/(?<name>[a-z0-9_-]+)")]
    private static partial Regex SnapStart();

    [GeneratedRegex("^\\s*exec\\s+\"?(?<path>/[^\\s\"'$]+)", RegexOptions.Multiline)]
    private static partial Regex LastRun();
}
