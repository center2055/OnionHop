using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Net;
using OnionHop.Core.Runtime;
using OnionHop.Core.Sites;
using OnionHop.Core.Storage;
using OnionHop.Tests.Engines;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;

namespace OnionHop.Tests.Connecting;

/// <summary>
/// A connection as the app has it, with real files, programs and ports. The programs are FakeTor, or on a machine of GitHub
/// the real ones.
/// </summary>
internal sealed class WholeConnection : IAsyncDisposable
{
    private readonly ComputerParts _computer;
    private readonly string _settings;
    private readonly UserData _data;

    private readonly ConcurrentQueue<Snapshot> _shown = new();

    private WholeConnection(ComputerParts computer, string settings, UserData data, RouteClient? web, Func<ConnectionParts, ConnectionParts> change, ITunnelHost helper)
    {
        (_computer, _settings, _data) = (computer, settings, data);
        Supply = web is null ? new BridgeSupply(computer, data) : new BridgeSupply(data.PublicBridges, OnlyThroughTor(web), (_, _) => throw new NotSupportedException(), computer.Time, new Random(1), computer.Log);
        Service = new ConnectionService(change(RealParts.Of(computer, data, Supply, helper, web ?? new RouteClient(computer.Time))));
        Service.Changed += _shown.Enqueue;
    }

    public ConnectionService Service { get; }

    public BridgeSupply Supply { get; }

    public SiteLists Lists => _data.SiteLists;

    /// <param name="computer">Where it runs.</param>
    /// <param name="web">Knows the websites of the test. Null: the real ones.</param>
    /// <param name="change">Puts something else in the place of a part.</param>
    /// <param name="helper">Null: one that only acts as if it had a tunnel.</param>
    public static async Task<WholeConnection> OpenAsync(ComputerParts computer, RouteClient? web, Func<ConnectionParts, ConnectionParts> change, ITunnelHost? helper = null)
    {
        var settings = Directory.CreateTempSubdirectory("settings-").FullName;
        return new WholeConnection(computer, settings, await UserData.OpenAsync(settings, Systems.Current, new FakeSecretProtection(), computer.Time, computer.Log), web, change, helper ?? new FakeTunnelHost(new CallLog()));
    }

    /// <summary>"Only my browser", the direct way, and ports that nobody else has.</summary>
    public ConnectionRequest Request { get; } = ConnectionBench.Request with
    {
        Expert = ConnectionBench.Request.Expert with { SocksPort = FakeTorLab.FreePort(), HttpPort = FakeTorLab.FreePort() },
    };

    public IEnumerable<Snapshot> Shown => _shown;

    public int Running => EngineBench.Running(_computer.Programs);

    /// <summary>Fails if the connection does before.</summary>
    public async Task<Snapshot> UntilAsync(Func<Snapshot, bool> isIt, TimeSpan? limit = null)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            var shot = Service.Current;
            if (isIt(shot)) return shot;
            if (shot.State is ConnectionState.Failed failed) throw new InvalidOperationException($"The connection has failed: {failed.Report.Main}");
            if (Stopwatch.GetElapsedTime(started) > (limit ?? Patience.Limit)) throw new TimeoutException($"Still {shot.State.GetType().Name}, {shot.Attempts.LastOrDefault()?.Percent} percent");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>With the address of the exit, which a new connection does not know for a moment, if the engine tells its route at all.</summary>
    public Task<Snapshot> ConnectedAsync(TimeSpan? limit = null) => UntilAsync(
        shot => shot is { State: ConnectionState.Connected { Exit: not null }, Route.Knowledge: RouteKnowledge.Known }
            or { State: ConnectionState.Connected { Exit: null }, Route.Knowledge: RouteKnowledge.EngineDoesNotTell },
        limit);

    /// <summary>As a browser does that follows the proxy of the system.</summary>
    public async Task<string> OpenAsync(Uri page)
    {
        using var client = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"http://127.0.0.1:{Service.Current.Ports!.Http}") });
        return await client.GetStringAsync(page, TestContext.Current.CancellationToken);
    }

    public void KillEngine() => EngineBench.Kill(_computer.Programs);

    public async ValueTask DisposeAsync()
    {
        await Service.DisposeAsync();
        await Supply.DisposeAsync();
        await _data.DisposeAsync();
        Directory.Delete(_settings, recursive: true);
    }

    /// <summary>The websites of a test are only behind its Tor. On any other way the question would really go out.</summary>
    private static AskWeb OnlyThroughTor(RouteClient web) =>
        (way, question, cancel) => way is WebWay.ThroughTor ? web.AskAsync(way, question, cancel) : throw new InvalidOperationException($"{question.Address} on the way {way}");
}
