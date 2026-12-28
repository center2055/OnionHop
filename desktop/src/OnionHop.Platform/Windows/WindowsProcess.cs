using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace OnionHop.Platform.Windows;

[SupportedOSPlatform("windows")]
internal static partial class WindowsProcess
{
    private const uint OnlyBasics = 0x1000;
    private const int LongestPath = 32 * 1024;

    /// <summary>Far more than there ever are. The order can change meanwhile, and then the walk could go round in circles.</summary>
    private const int MostWindows = 100_000;

    /// <summary>
    /// The file of a running program. .NET asks for more than it needs and gets nothing for one that runs as administrator,
    /// as OnionHop 3 often does. Null: it is gone.
    /// </summary>
    public static string? PathOf(int id)
    {
        using var process = OpenProcess(OnlyBasics, inherit: false, id);
        var path = new char[LongestPath];
        var length = path.Length;
        return !process.IsInvalid && QueryFullProcessImageName(process, 0, path, ref length) ? new string(path, 0, length) : null;
    }

    /// <summary>Hidden ones count too. Windows shows those of all programs of this user, also of one that runs as administrator.</summary>
    public static bool HasWindow(int id)
    {
        var window = FindWindowEx(parent: 0, after: 0, kind: null, title: null);
        for (var count = 0; window != 0 && count < MostWindows; count++)
        {
            _ = GetWindowThreadProcessId(window, out var owner);
            if (owner == id) return true;
            window = FindWindowEx(parent: 0, window, kind: null, title: null);
        }

        return false;
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string? kind, string? title);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out int process);

    [LibraryImport("kernel32.dll")]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] path, ref int length);
}
