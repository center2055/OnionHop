using System.Runtime.Versioning;
using System.Text;

namespace OnionHop.Helper.Windows;

/// <summary>
/// The name under which the filters of Windows know a program: its path with Windows' own name of the drive, in small
/// letters. It is kept as text, because Windows gives it out only while the file is there, and a block outlives that.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe class ProgramName
{
    private const string LongPathMark = @"\\?\";
    private const int LongestPath = 32_768;

    /// <summary>Behind every link, and once more with the short 8.3 form if there is one. Empty: there is no such file here.</summary>
    public static IReadOnlyList<string> AllOf(string path) =>
        RealPath(path) is { } real ? [.. ((string?[])[Of(real), ShortForm.Of(real) is { } shorter ? Of(shorter) : null]).OfType<string>().Distinct()] : [];

    public static byte[] ToBytes(string name) => Encoding.Unicode.GetBytes(name + '\0');

    public static string FromBytes(ReadOnlySpan<byte> bytes) => Encoding.Unicode.GetString(bytes).TrimEnd('\0');

    private static string? Of(string path)
    {
        FilterNative.ByteBlob* id;
        fixed (char* text = path)
        {
            if (FilterNative.FwpmGetAppIdFromFileName0(text, &id) != 0) return null;
        }

        try
        {
            return FromBytes(new(id->Data, (int)id->Size));
        }
        finally
        {
            FilterNative.FwpmFreeMemory0((void**)&id);
        }
    }

    /// <summary>Asks only for the name of the file, which is allowed also where nobody may read it, such as for apps of the store.</summary>
    private static string? RealPath(string path)
    {
        if (!ShortForm.IsOnThisComputer(path)) return null;
        using var file = Native.CreateFile(path, access: 0, Native.ShareEverything, 0, Native.OpenExisting, 0, 0);
        if (file.IsInvalid) return null;
        var text = new char[LongestPath];
        fixed (char* first = text)
        {
            var length = Native.GetFinalPathNameByHandle(file, first, text.Length, 0);
            var real = length > 0 && length < text.Length ? new string(first, 0, length) : "";
            real = real.StartsWith(LongPathMark, StringComparison.Ordinal) ? real[LongPathMark.Length..] : real;

            // A drive that hangs in a folder of another one has no letter, and then the path that was given has to do.
            return ShortForm.IsOnThisComputer(real) ? real : path;
        }
    }
}
