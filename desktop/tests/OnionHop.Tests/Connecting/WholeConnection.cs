using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// A connection as the app has it, with real files, programs and ports. The programs are FakeTor, or on a machine of GitHub
/// the real ones.
/// </summary>
internal sealed class WholeConnection : IAsyncDisposable
{
    private readonly ComputerParts _computer;
    private readonly string _memory = Directory.CreateTempSubdirectory("networks-").FullName;
    private readonly ConcurrentQueue<Snapshot> _shown = new();

    /// <param name="computer">Where it runs.</param>
    /// <param name="change">Puts something else in the place of a part.</param>
    public WholeConnection(ComputerParts computer, Func<ConnectionParts, ConnectionParts> change)
    {
        _computer = computer;
        var bridges = new BridgeKnowledge(
            () => PlanningSamples.Bundled, () => PlanningSamples.NoAdvice, (_, _) => Task.FromResult(BridgeTestResult.None), PlanningSamples.Countries, () => new CountrySignals(null, null, null, []));
        var tunnel = new TunnelParts(new FakeTunnelHost(new CallLog()), _ => throw new NotSupportedException(), (_, _) => throw new NotSupportedException());
        var parts = RealParts.Of(computer, new NetworkMemoryFile(Path.Combine(_memory, "networks.json")), bridges, country => country != "aq", tunnel);
        Service = new ConnectionService(change(parts));
        Service.Changed += _shown.Enqueue;
    }

    public ConnectionService Service { get; }

    /// <summary>"Only my browser", the direct way, and ports that nobody else has.</summary>
    public ConnectionRequest Request { get; } = ConnectionBench.Request with
    {
        Expert = ConnectionBench.Request.Expert with { SocksPort = FakeTorLab.FreePort(), HttpPort = FakeTorLab.FreePort() },
    };

    public IEnumerable<Snapshot> Shown => _shown;

    public int Running => EngineBench.Running(_computer.Programs);

    /// <summary>Fails if the connection does before.</summary>
    public async Task<Snapshot> UntilAsync(Func<Snapshot, bool> isIt, TimeSpan limit)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            var shot = Service.Current;
            if (isIt(shot)) return shot;
            if (shot.State is ConnectionState.Failed failed) throw new InvalidOperationException($"The connection has failed: {failed.Report.Main}");
            if (Stopwatch.GetElapsedTime(started) > limit) throw new TimeoutException($"Still {shot.State.GetType().Name}, {shot.Attempts.LastOrDefault()?.Percent} percent");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>With the address of the exit, which a new connection does not know for a moment.</summary>
    public Task<Snapshot> ConnectedAsync(TimeSpan limit) => UntilAsync(shot => shot.State is ConnectionState.Connected { Exit: not null } && shot.Route.Exit is not null, limit);

    /// <summary>As a browser does that follows the proxy of the system.</summary>
    public async Task<string> OpenAsync(Uri page)
    {
        using var client = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"http://127.0.0.1:{Service.Current.Ports!.Http}") });
        return await client.GetStringAsync(page, TestContext.Current.CancellationToken);
    }

    /// <summary>Only the program that this connection has started, as a virus scanner or a crash ends it.</summary>
    public void KillEngine()
    {
        foreach (var process in Process.GetProcessesByName("tor"))
        {
            using (process)
            {
                if (process.MainModule?.FileName.StartsWith(_computer.Programs, StringComparison.OrdinalIgnoreCase) == true) process.Kill();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Service.DisposeAsync();
        Directory.Delete(_memory, recursive: true);
    }
}
