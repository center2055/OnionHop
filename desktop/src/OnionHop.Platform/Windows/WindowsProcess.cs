using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace OnionHop.Platform.Windows;

[SupportedOSPlatform("windows")]
internal static partial class WindowsProcess
{
    private const uint OnlyBasics = 0x1000;
    private const int LongestPath = 32 * 1024;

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

    [LibraryImport("kernel32.dll")]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, [Out] char[] path, ref int length);
}
