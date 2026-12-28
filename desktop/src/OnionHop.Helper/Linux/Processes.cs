using System.Diagnostics;

namespace OnionHop.Helper.Linux;

internal static class Processes
{
    /// <summary>By the file from which they were started, also if somebody has replaced it since. Whoever gets them disposes of them.</summary>
    public static IEnumerable<Process> OfFile(Func<string, bool> isWanted)
    {
        foreach (var process in Process.GetProcesses())
        {
            if (FileOf(process.Id) is { } file && isWanted(file)) yield return process;
            else process.Dispose();
        }
    }

    /// <summary>Null: it has just ended, or it belongs to the kernel.</summary>
    public static string? FileOf(int process)
    {
        const string replaced = " (deleted)";
        try
        {
            var file = new FileInfo($"/proc/{process}/exe").LinkTarget;
            return file?.EndsWith(replaced, StringComparison.Ordinal) == true ? file[..^replaced.Length] : file;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
