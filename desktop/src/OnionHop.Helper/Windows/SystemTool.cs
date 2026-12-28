using System.Runtime.Versioning;
using System.Text;

namespace OnionHop.Helper.Windows;

/// <summary>Runs the tools of Windows itself, one after the other, and waits for their end.</summary>
[SupportedOSPlatform("windows")]
internal sealed class SystemTool(TimeProvider time)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>It takes some seconds only to start, and its commands for the firewall are slow.</summary>
    private static readonly TimeSpan ScriptLimit = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Modules come from the folder of Windows alone. The first place to look would otherwise be the documents of the user,
    /// where any program can put one, and this runs as administrator.
    /// </summary>
    private const string BeforeScript = """
        $env:PSModulePath = "$PSHOME\Modules"
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        trap { Write-Output "ERROR $($_.Exception.Message)"; exit 1 }

        """;

    public Task<(int ExitCode, IReadOnlyList<string> Said)> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancel) => RunAsync(tool, arguments, Limit, cancel);

    /// <summary>For the parts of Windows that have no other door for programs.</summary>
    /// <returns>Its lines. A script that fails says so in the last one.</returns>
    public Task<(int ExitCode, IReadOnlyList<string> Said)> RunScriptAsync(string script, CancellationToken cancel) =>
        RunAsync(
            @"WindowsPowerShell\v1.0\powershell.exe",
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(BeforeScript + script))],
            ScriptLimit,
            cancel);

    private async Task<(int ExitCode, IReadOnlyList<string> Said)> RunAsync(string tool, IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancel)
    {
        var said = new List<string>();
        void Add(string line)
        {
            lock (said) said.Add(line.Trim());
        }

        using var process = new ChildProgram(Path.Combine(Environment.SystemDirectory, tool), arguments, Environment.SystemDirectory, Add);
        try
        {
            return (await process.Ended.WaitAsync(limit, time, cancel).ConfigureAwait(false), said);
        }
        catch (TimeoutException error)
        {
            throw new IOException($"{Path.GetFileName(tool)} did not end in time.", error);
        }
        finally
        {
            process.Kill();
        }
    }
}
