using System.ComponentModel;
using System.Diagnostics;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

internal sealed record ToolAnswer(int ExitCode, string Output, string Errors)
{
    /// <summary>In one line, for the log.</summary>
    public string Said => string.Join(' ', $"{Errors} {Output}".Split((char[])['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

/// <summary>The small programs of the system through which Linux is changed.</summary>
internal interface ILinuxTools
{
    /// <summary>Null: there is no such program here.</summary>
    /// <exception cref="IOException">It did not end in time.</exception>
    ToolAnswer? Run(string tool, IReadOnlyList<string> arguments, string input = "");

    /// <summary>Lets it run until it is disposed. Null: there is no such program here.</summary>
    /// <param name="tool">Its name without a folder.</param>
    /// <param name="arguments">Each as one text.</param>
    /// <param name="line">Gets every line that it says, on another thread.</param>
    IDisposable? Follow(string tool, IReadOnlyList<string> arguments, Action<string> line);
}

/// <summary>
/// Without a shell, with none of the variables of the user, and only from folders in which nobody but root can put something.
/// </summary>
internal sealed class LinuxTools : ILinuxTools
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>What a tool says is read, so it always has to be in the same language.</summary>
    public static IReadOnlyDictionary<string, string> Variables { get; } = new Dictionary<string, string> { ["PATH"] = string.Join(':', LinuxFolders.OfTools), ["LC_ALL"] = "C" };

    public ToolAnswer? Run(string tool, IReadOnlyList<string> arguments, string input = "")
    {
        if (LinuxFolders.ToolNamed(tool) is not { } program) return null;
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = "/",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Clear();
        foreach (var (name, value) in Variables) start.Environment[name] = value;
        try
        {
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(input);
            process.StandardInput.Close();
            if (Task.WaitAll([output, errors], Limit) && process.WaitForExit(Limit)) return new ToolAnswer(process.ExitCode, output.Result, errors.Result);
            process.Kill();
            throw new IOException($"{tool} did not end in time.");
        }
        catch (Win32Exception error)
        {
            throw new IOException($"{tool} cannot be started: {error.Message}", error);
        }
    }

    public IDisposable? Follow(string tool, IReadOnlyList<string> arguments, Action<string> line) =>
        LinuxFolders.ToolNamed(tool) is { } program ? new Followed(new ChildProgram(program, arguments, "/", line, Variables)) : null;

    private sealed class Followed(ChildProgram program) : IDisposable
    {
        public void Dispose()
        {
            program.Kill();
            program.Dispose();
        }
    }
}

internal static class LinuxToolsText
{
    /// <summary>For a call that has to work.</summary>
    /// <exception cref="IOException">There is no such program, or it says no.</exception>
    public static string Do(this ILinuxTools tools, string tool, IReadOnlyList<string> arguments, string input = "") => tools.Run(tool, arguments, input) switch
    {
        null => throw new IOException($"There is no {tool} on this computer."),
        { ExitCode: 0 } answer => answer.Output,
        var answer => throw new IOException($"{tool} says no: {answer.Said}"),
    };
}
