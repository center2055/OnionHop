using System.ComponentModel;
using System.Diagnostics;
using OnionHop.Core;
using OnionHop.Platform.Windows;

namespace OnionHop.Platform;

/// <summary>
/// Finds an OnionHop 3 that is open. It uses the same ports and the same Tor. The programs have the same names as ours, so
/// the version decides.
/// </summary>
internal static class OldVersion
{
    /// <summary>The first number of V4 while it is a preview, 3.99.</summary>
    private static readonly Version FirstOfOurs = new(3, 99);

    public static bool IsOpen() => RunningPrograms().Select(VersionOf).Any(version => version is not null && IsOld(version));

    internal static bool IsOld(Version version) => version.Major == 3 && version < FirstOfOurs;

    /// <summary>The library beside the program says it on all systems. Null: there is none, and 3.x always had one.</summary>
    internal static Version? VersionOf(string program)
    {
        var library = (program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? program[..^4] : program) + ".dll";
        if (!File.Exists(library)) return null;
        var info = FileVersionInfo.GetVersionInfo(library);
        return new Version(info.FileMajorPart, info.FileMinorPart);
    }

    private static IEnumerable<string> RunningPrograms()
    {
        foreach (var name in new[] { Contracts.Programs.App, Contracts.Programs.CommandLine })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    if (process.Id != Environment.ProcessId && !IsHelper(process) && PathOf(process) is { } path) yield return path;
                }
            }
        }
    }

    /// <summary>
    /// The helper of 3.x is the same program and can run since the logon, whether or not somebody uses OnionHop 3. It has no
    /// window, not even a hidden one as the program in the tray has.
    /// </summary>
    private static bool IsHelper(Process process) => OperatingSystem.IsWindows() && process.ProcessName == Contracts.Programs.App && !WindowsProcess.HasWindow(process.Id);

    /// <summary>Null: it belongs to somebody else, or has just ended.</summary>
    private static string? PathOf(Process process)
    {
        try
        {
            return OperatingSystem.IsWindows() ? WindowsProcess.PathOf(process.Id) : process.MainModule?.FileName;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
