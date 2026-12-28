using System.Runtime.Versioning;

namespace OnionHop.Helper.Windows;

/// <summary>The short 8.3 form of a path, such as C:\PROGRA~1.</summary>
[SupportedOSPlatform("windows")]
internal static class ShortForm
{
    /// <summary>Asking a share would send the administrator's login to it.</summary>
    public static bool IsOnThisComputer(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && new DriveInfo(path[..1]).DriveType != DriveType.Network;

    /// <summary>Null: there is no such file.</summary>
    public static unsafe string? Of(string path)
    {
        if (!IsOnThisComputer(path)) return null;
        var size = Native.GetShortPathName(path, null, 0);
        if (size <= 0) return null;
        var text = new char[size];
        fixed (char* first = text)
        {
            var length = Native.GetShortPathName(path, first, size);
            return length > 0 && length < size ? new string(first, 0, length) : null;
        }
    }
}
