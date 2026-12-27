using System.Runtime.InteropServices;

namespace OnionHop.Platform;

public static partial class FrontWindow
{
    private const int AnyProcess = -1;

    /// <summary>
    /// Windows lets only the program that the user has just used bring a window to the front. A second start is that one and
    /// passes the right on. Otherwise the window of the first one would stay behind the others and only blink in the bar.
    /// </summary>
    public static void LetAnotherProgramHaveIt()
    {
        if (OperatingSystem.IsWindows()) AllowSetForegroundWindow(AnyProcess);
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
}
