using System.Globalization;

namespace OnionHop.Tunnel;

public static class LinuxProcesses
{
    /// <summary>Everybody can see the names of all processes, but Linux keeps only their first 15 letters.</summary>
    public static bool HasOneNamed(params string[] names) => Directory.EnumerateDirectories("/proc").Any(folder => IsProcess(folder) && names.Contains(NameOf(folder)));

    /// <summary>Null: there is no such process.</summary>
    public static string? NameOf(int process) => NameOf(string.Create(CultureInfo.InvariantCulture, $"/proc/{process}"));

    private static bool IsProcess(string folder) => Path.GetFileName(folder).All(char.IsAsciiDigit);

    private static string? NameOf(string folder)
    {
        try
        {
            return File.ReadAllText(Path.Combine(folder, "comm")).TrimEnd('\n');
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
