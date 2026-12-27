using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OnionHop.Platform.Windows;

[SupportedOSPlatform("windows")]
internal static partial class WindowsLanguages
{
    /// <summary>LOCALE_NAME_MAX_LENGTH, with the zero at the end.</summary>
    private const int LongestName = 85;

    /// <summary>That of the user and that of Windows, such as fa-IR.</summary>
    public static ImmutableArray<string> Read()
    {
        var name = new char[LongestName];
        var ofUser = new string(name, 0, LengthOf(GetUserDefaultLocaleName(name, name.Length)));
        var ofWindows = new string(name, 0, LengthOf(GetSystemDefaultLocaleName(name, name.Length)));
        return [.. new[] { ofUser, ofWindows }.Where(language => language.Length > 0).Distinct()];
    }

    /// <summary>The zero at the end is counted too. If it did not work, nothing is.</summary>
    private static int LengthOf(int count) => Math.Max(0, count - 1);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetUserDefaultLocaleName([Out] char[] name, int length);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int GetSystemDefaultLocaleName([Out] char[] name, int length);
}
