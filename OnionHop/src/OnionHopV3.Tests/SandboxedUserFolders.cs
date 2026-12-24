using System;
using System.IO;
using System.Runtime.CompilerServices;
using OnionHopV3.Core.Platform;

namespace OnionHopV3.Tests;

/// <summary>
/// Points the user's folders at a throwaway one before any test runs, so tests that build a whole
/// client (which logs, and reads and writes its settings) never touch the OnionHop data of whoever
/// runs them.
/// </summary>
internal static class SandboxedUserFolders
{
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), $"onionhop-tests-{Environment.ProcessId}");

    [ModuleInitializer]
    internal static void Redirect()
    {
        // Windows derives AppData from USERPROFILE, the others from HOME and the XDG folders.
        Directory.CreateDirectory(Root);
        Environment.SetEnvironmentVariable(OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME", Root);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", null);
        AppDirectories.TestRoot = Root;

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { Directory.Delete(Root, recursive: true); } catch { }
        };
    }
}
