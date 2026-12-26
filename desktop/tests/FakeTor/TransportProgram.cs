using System.Diagnostics;
using FakeTor.Configuration;

namespace FakeTor;

/// <summary>Runs a pluggable transport as Tor does. Only its start is checked, no byte is sent through it.</summary>
internal static class TransportProgram
{
    private static readonly TimeSpan TimeToEnd = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Starts every program that a bridge of the torrc needs, as soon as the network is on. With DisableNetwork they end, and
    /// afterwards they are started again (measured).
    /// </summary>
    public static async Task RunAllAsync(FakeTorProcess tor, CancellationToken cancel)
    {
        while (true)
        {
            await tor.Network.WaitUntilOnAsync(cancel);
            int timesOff = tor.Network.TimesSwitchedOff;
            using var off = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var needed = tor.Config.Bridges.Select(bridge => bridge.Transport).ToHashSet();
            var programs = Task.WhenAll(tor.Config.Transports
                .Where(line => line.Command.Count > 0 && line.Names.Any(needed.Contains))
                .Select(line => RunAsync(tor, line, off.Token, cancel)));
            try
            {
                await tor.Network.WaitUntilAsync(() => tor.Network.TimesSwitchedOff > timesOff, cancel);
            }
            finally
            {
                await off.CancelAsync();
                await programs;
            }
        }
    }

    private static async Task RunAsync(FakeTorProcess tor, TransportLine line, CancellationToken off, CancellationToken torEnds)
    {
        string program = line.Command[0];
        using var process = new Process { StartInfo = DescribeStart(tor, line) };
        var endedByTor = false;
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            tor.Log.Warn($"Managed proxy at '{program}' failed at launch.");
            return;
        }

        try
        {
            while (await process.StandardOutput.ReadLineAsync(off) is { } text)
            {
                endedByTor |= text.StartsWith("PROXY-ERROR ", StringComparison.Ordinal);
                Take(text, tor);
            }
            await process.WaitForExitAsync(off);
        }
        catch (OperationCanceledException)
        {
            endedByTor = true;
        }
        finally
        {
            await EndAsync(process);
        }

        // Of a program that it has ended itself, Tor no longer knows the name.
        if (!torEnds.IsCancellationRequested)
            tor.Log.Warn($"Managed proxy \"{(endedByTor ? "N/A" : program)}\" having PID {process.Id} terminated with status code {process.ExitCode}");
    }

    /// <summary>The program hears all names of its line, also of those that no bridge needs (measured with Tor 0.4.9).</summary>
    private static ProcessStartInfo DescribeStart(FakeTorProcess tor, TransportLine line) =>
        new(line.Command[0], line.Command.Skip(1))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            Environment =
            {
                ["TOR_PT_MANAGED_TRANSPORT_VER"] = "1",
                ["TOR_PT_STATE_LOCATION"] = Path.Combine(tor.Options["DataDirectory"]!, "pt_state"),
                ["TOR_PT_CLIENT_TRANSPORTS"] = string.Join(',', line.Names),
                ["TOR_PT_PROXY"] = ProxyAddress(tor.Options),
                ["TOR_PT_EXIT_ON_STDIN_CLOSE"] = "1",
            },
        };

    /// <summary>With the login as it stands in the torrc: Tor escapes nothing here.</summary>
    private static string? ProxyAddress(TorOptions options)
    {
        if (options["HTTPSProxy"] is { } web) return $"http://{(options["HTTPSProxyAuthenticator"] is { } login ? $"{login}@" : "")}{web}";
        if (options["Socks5Proxy"] is not { } socks) return null;
        return $"socks5://{(options["Socks5ProxyUsername"] is { } user ? $"{user}:{options["Socks5ProxyPassword"]}@" : "")}{socks}";
    }

    /// <summary>Lines such as "CMETHOD obfs4 socks5 192.0.2.1:1234". The program says with them which transports are ready.</summary>
    private static void Take(string text, FakeTorProcess tor)
    {
        string[] words = text.Split(' ');
        if (words is ["CMETHOD", var name, _, var address])
        {
            int colon = address.LastIndexOf(':');
            tor.Raise("TRANSPORT_LAUNCHED", $"client {name} {address[..colon]} {address[(colon + 1)..]}");
        }
        else if (words is ["PROXY-ERROR", ..])
        {
            tor.Log.Warn($"Managed proxy failed to configure the pluggable transport's outgoing proxy. ({string.Join(' ', words[1..])})");
        }
        else if (words is ["CMETHOD-ERROR", var broken, ..])
        {
            tor.Log.Warn($"Client managed proxy encountered a method error. ({broken} {string.Join(' ', words[2..])})");
        }
    }

    /// <summary>A transport ends when its input is closed. One that does not is killed.</summary>
    private static async Task EndAsync(Process process)
    {
        if (process.HasExited)
            return;
        process.StandardInput.Close();
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeToEnd);
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }
}
