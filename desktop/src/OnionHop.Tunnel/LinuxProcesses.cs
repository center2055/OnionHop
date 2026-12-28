using System.Globalization;

namespace OnionHop.Tunnel;

public static class LinuxProcesses
{
    /// <summary>Everybody can see the names of all processes, but Linux keeps only their first 15 letters. One that has ended does not count.</summary>
    public static bool HasOneNamed(params string[] names) => Directory.EnumerateDirectories("/proc").Any(folder => IsProcess(folder) && names.Contains(NameOf(folder)));

    /// <summary>Null: there is no such process, or it has ended.</summary>
    public static string? NameOf(int process) => NameOf(string.Create(CultureInfo.InvariantCulture, $"/proc/{process}"));

    /// <summary>
    /// The name in the line that Linux has about a process, such as "42 (tor) S 1", and a name can have brackets itself. Null:
    /// it has ended, and only its number is still there. In a container nobody may ever take that away.
    /// </summary>
    internal static string? LivingName(string line)
    {
        const string ended = "ZX";
        int start = line.IndexOf('('), end = line.LastIndexOf(") ", StringComparison.Ordinal);
        return start < 0 || end < start || ended.Contains(line[end + 2], StringComparison.Ordinal) ? null : line[(start + 1)..end];
    }

    private static bool IsProcess(string folder) => Path.GetFileName(folder).All(char.IsAsciiDigit);

    private static string? NameOf(string folder)
    {
        try
        {
            return LivingName(File.ReadAllText(Path.Combine(folder, "stat")));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
