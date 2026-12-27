using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace OnionHop.Platform.Windows;

[SupportedOSPlatform("windows")]
internal static partial class WindowsFile
{
    private const int LongestPath = 32 * 1024;
    private const string LongPrefix = @"\\?\", SharePrefix = @"\\?\UNC\";

    /// <summary>
    /// The path as the disk writes it, without links, junctions and short names. The tunnel compares letter by letter, and
    /// Windows names a running program by a mix of this and of how it was started.
    /// </summary>
    /// <exception cref="IOException">The file cannot be opened.</exception>
    public static string RealPath(string path)
    {
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var text = new char[LongestPath];
        var length = GetFinalPathNameByHandle(file, text, text.Length, 0);
        if (length is 0 || length >= text.Length) return path;
        var real = new string(text, 0, length);
        return real.StartsWith(SharePrefix, StringComparison.Ordinal) ? $@"\\{real[SharePrefix.Length..]}"
            : real.StartsWith(LongPrefix, StringComparison.Ordinal) ? real[LongPrefix.Length..]
            : real;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, int size, uint flags);
}
