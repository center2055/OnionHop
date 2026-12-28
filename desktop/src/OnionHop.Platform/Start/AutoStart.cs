using OnionHop.Core;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.Platform.Start;

/// <summary>Lets the system start OnionHop together with the computer. It belongs to the user and needs no administrator.</summary>
public sealed class AutoStart
{
    private readonly SystemKind _system;
    private readonly IAutoStartPlace _place;
    private readonly string? _program;
    private readonly string _macLabel;
    private readonly Func<string, bool> _exists;

    /// <param name="system">Decides about the form of the entry.</param>
    /// <param name="place">Where it is written.</param>
    /// <param name="program">The path of OnionHop. Null: the system does not tell it.</param>
    /// <param name="macLabel">The name for macOS, which is also in the entry.</param>
    /// <param name="exists">Whether there is such a file.</param>
    internal AutoStart(SystemKind system, IAutoStartPlace place, string? program, string macLabel, Func<string, bool> exists) =>
        (_system, _place, _program, _macLabel, _exists) = (system, place, program, macLabel, exists);

    /// <summary>What the user starts: of an AppImage the file itself. Null: the system does not tell it.</summary>
    public static string? ProgramPath => AutoStartEntry.ProgramPath(
        Environment.ProcessPath, Environment.GetEnvironmentVariable("APPIMAGE"), Environment.GetEnvironmentVariable("APPDIR"));

    /// <param name="preview">A preview has an entry of its own, so that an installed 3.x keeps its one.</param>
    public static AutoStart OfThisComputer(bool preview)
    {
        var suffix = preview ? "-preview" : "";
        var label = Contracts.AutoStart.MacLaunchAgent + suffix;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new AutoStart(Systems.Current, Place(), ProgramPath, label, File.Exists);

        IAutoStartPlace Place()
        {
            if (OperatingSystem.IsWindows()) return new RegistryPlace(Contracts.AutoStart.WindowsValueName + suffix);
            if (OperatingSystem.IsMacOS())
            {
                var agents = Path.Combine(home, "Library", "LaunchAgents");
                return new FilePlace(Path.Combine(agents, $"{label}.plist"), preview ? null : Path.Combine(agents, $"{Contracts.OldVersion.MacLaunchAgent}.plist"));
            }

            var file = Path.Combine(home, Contracts.AutoStart.LinuxDesktopFile);
            return new FilePlace(Path.ChangeExtension(file, null) + suffix + Path.GetExtension(file));
        }
    }

    /// <exception cref="IOException">The system does not let us, or does not tell where OnionHop lies.</exception>
    public Task SetAsync(StartWithComputer choice) => InBackground(() =>
    {
        if (choice == StartWithComputer.Off) _place.Remove();
        else _place.Write(EntryFor(choice));
    });

    /// <summary>
    /// Points the entry to this program if the one in it is gone. Up to 3.12 an AppImage wrote the folder that it was in for
    /// that one run. An entry that works, or that somebody else has written, stays as it is.
    /// </summary>
    public Task RepairAsync(StartWithComputer choice) => InBackground(() =>
    {
        if (choice == StartWithComputer.Off || _place.Read() is not { } entry || ProgramIn(entry) is not { } program || _exists(program)) return;
        _place.Write(_system == SystemKind.Linux ? AutoStartEntry.WithLinuxProgram(entry, Program, IsMinimized(choice)) : EntryFor(choice));
    });

    private string Program => _program ?? throw new IOException("The system does not tell where OnionHop lies.");

    private static bool IsMinimized(StartWithComputer choice) => choice == StartWithComputer.Tray;

    private string EntryFor(StartWithComputer choice) => _system switch
    {
        SystemKind.Windows => AutoStartEntry.ForWindows(Program, IsMinimized(choice)),
        SystemKind.MacOS => AutoStartEntry.ForMac(_macLabel, Program, IsMinimized(choice)),
        _ => AutoStartEntry.ForLinux(Program, IsMinimized(choice)),
    };

    private string? ProgramIn(string entry) => _system switch
    {
        SystemKind.Windows => AutoStartEntry.ProgramInWindows(entry),
        SystemKind.MacOS => AutoStartEntry.ProgramInMac(entry),
        _ => AutoStartEntry.ProgramInLinux(entry),
    };

    /// <summary>The registry and the disk can be slow at the logon, when this runs.</summary>
    private static Task InBackground(Action work) => Task.Run(() =>
    {
        try
        {
            work();
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new IOException(error.Message, error);
        }
    });
}
