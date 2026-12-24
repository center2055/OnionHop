using System.Diagnostics;
using FakeTor.Configuration;

namespace FakeTor;

/// <summary>Runs a pluggable transport as Tor does. Only its start is checked, no byte is sent through it.</summary>
internal static class TransportProgram
{
    private static readonly TimeSpan TimeToEnd = TimeSpan.FromSeconds(1);

    /// <summary>Starts every program that a bridge of the torrc needs, as soon as the network is on.</summary>
    public static async Task RunAllAsync(FakeTorProcess tor, CancellationToken cancel)
    {
        await tor.Network.WaitUntilOnAsync(cancel);
        var needed = tor.Config.Bridges.Select(bridge => bridge.Transport).ToHashSet();
        await Task.WhenAll(tor.Config.Transports
            .Where(line => line.Command.Count > 0 && line.Names.Any(needed.Contains))
            .Select(line => RunAsync(tor, line, line.Names.Where(needed.Contains), cancel)));
    }

    private static async Task RunAsync(FakeTorProcess tor, TransportLine line, IEnumerable<string> names, CancellationToken cancel)
    {
        string program = line.Command[0];
        using var process = new Process { StartInfo = DescribeStart(tor, line.Command, names) };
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
            while (await process.StandardOutput.ReadLineAsync(cancel) is { } text)
                Take(text, tor);
            await process.WaitForExitAsync(cancel);
            tor.Log.Warn($"Managed proxy \"{program}\" having PID {process.Id} terminated with status code {process.ExitCode}");
        }
        finally
        {
            await EndAsync(process);
        }
    }

    private static ProcessStartInfo DescribeStart(FakeTorProcess tor, IReadOnlyList<string> command, IEnumerable<string> names) =>
        new(command[0], command.Skip(1))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            Environment =
            {
                ["TOR_PT_MANAGED_TRANSPORT_VER"] = "1",
                ["TOR_PT_STATE_LOCATION"] = Path.Combine(tor.Options["DataDirectory"]!, "pt_state"),
                ["TOR_PT_CLIENT_TRANSPORTS"] = string.Join(',', names),
                ["TOR_PT_EXIT_ON_STDIN_CLOSE"] = "1",
            },
        };

    /// <summary>Lines such as "CMETHOD obfs4 socks5 192.0.2.1:1234". The program says with them which transports are ready.</summary>
    private static void Take(string text, FakeTorProcess tor)
    {
        string[] words = text.Split(' ');
        if (words is ["CMETHOD", var name, _, var address])
        {
            int colon = address.LastIndexOf(':');
            tor.Raise("TRANSPORT_LAUNCHED", $"client {name} {address[..colon]} {address[(colon + 1)..]}");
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
