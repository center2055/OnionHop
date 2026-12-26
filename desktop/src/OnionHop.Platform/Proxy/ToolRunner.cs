using System.ComponentModel;
using System.Diagnostics;

namespace OnionHop.Platform.Proxy;

internal sealed record ToolAnswer(int ExitCode, string Output, string Errors);

/// <summary>Runs small programs of the system.</summary>
internal interface IToolRunner
{
    /// <summary>Null: there is no such program here.</summary>
    /// <exception cref="IOException">It did not end in time.</exception>
    Task<ToolAnswer?> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancel);
}

/// <summary>Without a shell, so that nothing in a name can become a command.</summary>
internal sealed class ToolRunner(TimeProvider time) : IToolRunner
{
    internal static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);

    public async Task<ToolAnswer?> RunAsync(string tool, IReadOnlyList<string> arguments, CancellationToken cancel)
    {
        var start = new ProcessStartInfo(tool, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            return null;
        }

        process.StandardInput.Close();
        using var late = new CancellationTokenSource(TimeLimit, time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, late.Token);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(over.Token);
            var errors = process.StandardError.ReadToEndAsync(over.Token);
            await process.WaitForExitAsync(over.Token).ConfigureAwait(false);
            return new ToolAnswer(process.ExitCode, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            cancel.ThrowIfCancellationRequested();
            throw new IOException($"{Path.GetFileName(tool)} did not end in time.");
        }
    }
}
