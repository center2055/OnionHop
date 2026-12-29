using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Runtime;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Windows;
using OnionHop.Tunnel;

namespace OnionHop.Platform;

/// <summary>The programs on this computer. Only looks and changes nothing.</summary>
/// <param name="own">Where the programs of OnionHop lie.</param>
public sealed class InstalledApps(ImmutableArray<string> own) : IInstalledApps
{
    private readonly AppPlace _place = PlaceOnThisComputer();

    private AppChoices Choices => field ??= new(_place, File.Exists, FoldersIn, OperatingSystem.IsWindows() ? own.Add(Folder(Environment.SpecialFolder.Windows)) : own);

    /// <summary>On another thread, because hundreds of files are looked at.</summary>
    public Task<ImmutableArray<AppEntry>> ListAsync(CancellationToken cancel) => Task.Run(
        async () =>
        {
            if (OperatingSystem.IsWindows())
            {
                var menu = await WindowsMenu.ReadAsync().ConfigureAwait(false);
                return Choices.From(menu.Select(program => program with { Program = program.Program is null ? null : RealPathOrSame(program.Program) }), WindowsPrograms.Running());
            }

            // On macOS there is no tunnel yet that could follow a rule for a program.
            return OperatingSystem.IsLinux() ? Choices.From(new LinuxMenu(_place).Read(LinuxMenu.Folders()), LinuxPrograms.Running()) : [];
        },
        cancel);

    public Task<AppEntry?> ReadAsync(string file) => Task.Run(() =>
    {
        try
        {
            var program = OperatingSystem.IsWindows() ? WindowsFile.RealPath(file) : OperatingSystem.IsLinux() ? LinuxFile.RealPath(file) : file;
            return ProgramFile.IsProgram(program) ? Choices.EntryOf(new SeenProgram(OperatingSystem.IsWindows() ? WindowsPrograms.NameOf(program) : null, program)) : null;
        }
        catch (UnauthorizedAccessException error)
        {
            throw new IOException("The system does not let us read this file", error);
        }
    });

    /// <summary>A Flatpak sees its files under "/app", and nobody else does. By name or package nobody can tell.</summary>
    public Task<ImmutableHashSet<AppMatcher>> FindMissingAsync(ImmutableArray<AppMatcher> apps) => Task.Run(() => apps.Where(app => app.Kind switch
    {
        _ when app.Value.StartsWith("/app/", StringComparison.Ordinal) => false,
        MatchKind.ExactPath => !File.Exists(app.Value),
        MatchKind.AppFolder => !Directory.Exists(app.Value),
        _ => false,
    }).ToImmutableHashSet());

    private static AppPlace PlaceOnThisComputer()
    {
        if (!OperatingSystem.IsWindows()) return new AppPlace(Systems.Current, ["/opt", "/usr/lib", "/usr/lib64", "/usr/share", "/usr/local/lib", "/usr/local/share", "/app"]);
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        return new AppPlace(SystemKind.Windows, [Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(local, "Programs")], local);
    }

    private static IEnumerable<string> FoldersIn(string folder)
    {
        try
        {
            return [.. Directory.EnumerateDirectories(folder).Select(path => Path.GetFileName(path))];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private static string RealPathOrSame(string path)
    {
        try
        {
            return OperatingSystem.IsWindows() ? WindowsFile.RealPath(path) : path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }
}
