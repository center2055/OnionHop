using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Platform.Linux;

[SupportedOSPlatform("linux")]
internal static partial class LinuxFile
{
    /// <summary>
    /// The path without any link in it, because only by that one the kernel knows a program that runs. On some systems even
    /// /home is a link. A file that does not exist keeps its path.
    /// </summary>
    public static string RealPath(string path) => Resolve(path, 0) ?? path;

    [LibraryImport("libc", EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial string? Resolve(string path, nint room);
}
