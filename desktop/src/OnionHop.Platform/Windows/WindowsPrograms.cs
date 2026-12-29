using System.Diagnostics;
using System.Runtime.Versioning;
using OnionHop.Core.Computer;

namespace OnionHop.Platform.Windows;

/// <summary>What runs right now, and how programs call themselves.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsPrograms
{
    /// <summary>Only what runs in the session of the user. Services have one of their own.</summary>
    public static IEnumerable<SeenProgram> Running()
    {
        using var ours = Process.GetCurrentProcess();
        var files = new Dictionary<int, string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.SessionId == ours.SessionId && WindowsProcess.PathOf(process.Id) is { } path) files[process.Id] = path;
            }
        }

        // Windows itself has the most of them, and nobody needs their names.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + '\\';
        var users = WebView.FindUsers(files, WindowsProcess.ParentOf);
        return files.Values.Distinct(StringComparer.OrdinalIgnoreCase).Where(path => !path.StartsWith(windows, StringComparison.OrdinalIgnoreCase))
            .Select(path => new SeenProgram(NameOf(path), path, Pages: users.GetValueOrDefault(path)));
    }

    /// <summary>Null: it does not say.</summary>
    public static string? NameOf(string program)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(program).FileDescription?.Trim() is { Length: > 0 } name ? name : null;
        }
        catch (IOException)
        {
            // It has just been updated or taken away.
            return null;
        }
    }
}
