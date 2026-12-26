using System.Collections.Frozen;
using System.ComponentModel;
using System.Diagnostics;

namespace OnionHop.Core.Runtime;

/// <summary>
/// Stops engine programs that a crash of OnionHop has left behind, also those of 3.x. Many people have a Tor of their own,
/// such as that of Tor Browser, so only the full path counts and never the name alone (#74).
/// </summary>
internal static class Leftovers
{
    private static readonly TimeSpan TimeToEnd = TimeSpan.FromSeconds(4);

    /// <summary>A quick first look. The last ones are only in 3.x.</summary>
    private static readonly FrozenSet<string> Names = new[]
    {
        "tor", "lyrebird", "artihop", "webtunnel-client", "snowflake-client", "conjure-client", "dnstt-client",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static async Task StopAsync(string root, TimeProvider time, Action<string> log, CancellationToken cancel)
    {
        var below = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!Names.Contains(process.ProcessName) || process.MainModule?.FileName.StartsWith(below, StringComparison.OrdinalIgnoreCase) != true) continue;
                    log($"A {process.ProcessName} was left from an earlier start and is stopped");
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(cancel).WaitAsync(TimeToEnd, time, cancel).ConfigureAwait(false);
                }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException or TimeoutException)
                {
                    // It has just ended, or it belongs to another user. If it holds the port, the start says so.
                }
            }
        }
    }
}
