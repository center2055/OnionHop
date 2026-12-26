using System.Net;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.RealTor;

/// <summary>The real lyrebird in the place where a bridge has it: it takes obfs4 connections and passes them on to a relay.</summary>
internal sealed class RealObfs4Server : IAsyncDisposable
{
    private readonly EngineProcess _process;

    private RealObfs4Server(EngineProcess process, IPEndPoint endPoint, string cert) => (_process, EndPoint, Cert) = (process, endPoint, cert);

    public IPEndPoint EndPoint { get; }

    public string Cert { get; }

    public static async Task<RealObfs4Server> StartAsync(EngineFolders folders, IPEndPoint relay, CancellationToken cancel)
    {
        var state = Directory.CreateDirectory(Path.Combine(folders.Data, "obfs4-server")).FullName;
        var ready = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = new ProgramStart(TransportPrograms.FullPath(folders, Systems.Current), [], folders.Tor)
        {
            Environment = new Dictionary<string, string?>
            {
                ["TOR_PT_MANAGED_TRANSPORT_VER"] = "1",
                ["TOR_PT_STATE_LOCATION"] = state,
                ["TOR_PT_EXIT_ON_STDIN_CLOSE"] = "1",
                ["TOR_PT_SERVER_TRANSPORTS"] = "obfs4",
                ["TOR_PT_SERVER_BINDADDR"] = "obfs4-127.0.0.1:0",
                ["TOR_PT_ORPORT"] = relay.ToString(),
            },
            EndsWithInput = true,
        };

        // Such as "SMETHOD obfs4 127.0.0.1:1234 ARGS:cert=abc,iat-mode=0".
        var process = EngineProcess.Start(start, tieToUs: null, line =>
        {
            if (line.Split(' ') is ["SMETHOD", "obfs4", var place, var args, ..]) ready.TrySetResult([place, args]);
        }, TimeProvider.System);
        try
        {
            var words = await ready.Task.WaitAsync(FakeTorLab.Patience, cancel);
            return new RealObfs4Server(process, IPEndPoint.Parse(words[0]), words[1]["ARGS:".Length..].Split(',').Single(arg => arg.StartsWith("cert=", StringComparison.Ordinal))["cert=".Length..]);
        }
        catch
        {
            await process.DisposeAsync();
            throw;
        }
    }

    public ValueTask DisposeAsync() => _process.DisposeAsync();
}
