using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Bridges;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.Planning;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>A connection service among fakes, and a list of everything it has shown. Only the HTTP proxy is real, on any free port.</summary>
internal sealed class ConnectionBench : IAsyncDisposable
{
    private readonly ConcurrentQueue<Snapshot> _shown = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("connection-").FullName;
    private int _filesInUse;
    private bool _isDeleted;

    /// <param name="systemProxy">Instead of the fake one.</param>
    public ConnectionBench(ISystemProxy? systemProxy = null)
    {
        Engine = new FakeTorEngine(Calls);
        Proxy = new FakeSystemProxy(Calls);
        Helper = new FakeTunnelHost(Calls);
        Memory = new NetworkMemoryFile(Path.Combine(_folder, "networks.json"));
        Service = new ConnectionService(new ConnectionParts
        {
            IsOldVersionOpen = () => IsOldVersionOpen,
            PrepareFiles = PrepareFilesAsync,
            CreateEngine = (kind, _) =>
            {
                EngineKinds.Enqueue(kind);
                return Engine;
            },
            Bridges = new BridgeKnowledge(() => new BridgeLists(Known, Advice, FromTor), TestBridgesAsync, RenewAsync, PlanningSamples.Countries, () => new CountrySignals(null, null, null, [])),
            Network = new NetworkParts(Network, Memory, () => Cards, AnybodyAnswersAsync),
            CheckTraffic = CheckTrafficAsync,
            SystemProxy = systemProxy ?? Proxy,
            IsListening = port => ListeningPorts.Contains(port),
            Tunnel = new TunnelParts(Helper, folders => [Path.Combine(folders.Tor, "tor")], PlanTunnel, CheckTunnelAsync, _ => NoTunnel),
            Time = Time,
            Random = new Random(1),
            Log = line =>
            {
                Log.Enqueue(line);
                OnLog(line);
            },
        });
        Service.Changed += _shown.Enqueue;
    }

    /// <summary>Why there is no tunnel. Null: there is one.</summary>
    public Reason? NoTunnel { get; set; }

    /// <summary>The system proxy and one direct try.</summary>
    public static ConnectionRequest Request { get; } = new(
        new Coverage.Browser(),
        new BridgeChoice(BridgePolicy.Never, null, [], [], ViaAmpCache: false, Country: null),
        new RouteChoice(null, null),
        TorEngineKind.Classic,
        Block: false,
        Share: null,
        UpstreamProxy: null,
        Sites: [],
        new ExpertOptions(9050, HttpPort: 0, null, new TorOptions(null, null, 10, []), new TunnelOptions(null, null, true)));

    public static ConnectionRequest OnlyPorts { get; } = Request with { Coverage = new Coverage.PortOnly() };

    /// <summary>Everything through the tunnel. Without the block it comes after Tor.</summary>
    public static ConnectionRequest Whole { get; } = Request with { Coverage = new Coverage.WholeComputer([]) };

    public static ConnectionRequest Blocked { get; } = Whole with { Block = true };

    public static IPAddress ExitAddress { get; } = IPAddress.Parse("192.0.2.7");

    /// <summary>What the websites of the check say. It counts as it is at the end of a check.</summary>
    public IPAddress AddressSeen { get; set; } = ExitAddress;

    public CallLog Calls { get; } = new();

    public ConcurrentQueue<string> Log { get; } = new();

    /// <summary>The connection writes its lines while it works, so a test can hold it at one of them.</summary>
    public Action<string> OnLog { get; set; } = _ => { };

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));

    public FakeTorEngine Engine { get; }

    public ConcurrentQueue<TorEngineKind> EngineKinds { get; } = new();

    public FakeSystemProxy Proxy { get; }

    public FakeTunnelHost Helper { get; }

    public FakeNetwork Network { get; } = new();

    public NetworkMemoryFile Memory { get; }

    public bool IsOldVersionOpen { get; set; }

    public bool AreFilesInUse => _filesInUse > 0;

    public ImmutableArray<BridgeLine> Known { get; set; } = PlanningSamples.Known;

    public CircumventionMap Advice { get; set; } = PlanningSamples.NoAdvice;

    /// <summary>What Tor itself has given this user, by the country.</summary>
    public Func<string?, ImmutableArray<BridgeLine>> FromTor { get; set; } = _ => [];

    public ImmutableArray<NetworkCard> Cards { get; set; } =
        [new("Ethernet", "Ethernet", NetworkInterfaceType.Ethernet, IsUp: true, HasGateway: true, [IPAddress.Parse("192.168.1.20")])];

    /// <summary>Where other programs listen on this computer.</summary>
    public ConcurrentBag<int> ListeningPorts { get; } = [];

    /// <summary>Port and country of each renewal of the lists that has begun.</summary>
    public ConcurrentQueue<(int Port, string? Country)> Renewals { get; } = new();

    public bool IsRenewing { get; private set; }

    /// <summary>What the plan of the tunnel was made from, each time.</summary>
    public ConcurrentQueue<TunnelNeeds> TunnelNeeds { get; } = new();

    public ImmutableArray<AppRoute> TunnelApps { get; set; } = [];

    public ImmutableArray<SiteRoute> TunnelSites { get; set; } = [];

    /// <summary>Why there can be no plan.</summary>
    public Reason? TunnelProblem { get; set; }

    public Func<CancellationToken, Task> OnFiles { get; set; } = _ => Task.CompletedTask;

    public Func<CancellationToken, Task<Reason?>> OnCheck { get; set; } = _ => Task.FromResult<Reason?>(null);

    public Func<BridgeTestOrder, CancellationToken, Task<BridgeTestResult>> OnTest { get; set; } = (_, _) => Task.FromResult(BridgeTestResult.None);

    public Func<CancellationToken, Task<bool>> OnInternet { get; set; } = _ => Task.FromResult(true);

    /// <summary>Through which proxy it was asked whether there is internet, each time. Null: directly.</summary>
    public ConcurrentQueue<UpstreamProxy?> WaysToInternet { get; } = new();

    public Func<CancellationToken, Task<TunnelCarrying>> OnTunnelCheck { get; set; } = _ => Task.FromResult(TunnelCarrying.Yes);

    public ConnectionService Service { get; }

    public Snapshot[] Shown => [.. _shown];

    /// <summary>The names of all states, each once per visit.</summary>
    public string[] States
    {
        get
        {
            var names = new List<string>();
            foreach (var name in _shown.Select(shot => shot.State.GetType().Name))
            {
                if (names.LastOrDefault() != name) names.Add(name);
            }

            return [.. names];
        }
    }

    /// <param name="policy">Which ways may be tried.</param>
    /// <param name="country">Where the user says to be. Nothing is blocked in DE, a test of the bridges pays off in RU.</param>
    /// <param name="kind">Only for the policies that name one.</param>
    public static ConnectionRequest Bridges(BridgePolicy policy, string country = "DE", Transport? kind = null) =>
        Request with { Bridges = new BridgeChoice(policy, kind, [], [], ViaAmpCache: false, country) };

    /// <summary>Waits as a hanging program does: only a cancel ends it.</summary>
    public static async Task<Reason?> HangAsync(CancellationToken cancel)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
        return null;
    }

    public async Task<Snapshot> UntilAsync(Func<Snapshot, bool> isIt, [CallerArgumentExpression(nameof(isIt))] string what = "")
    {
        var found = new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Look(Snapshot shot)
        {
            if (isIt(shot)) found.TrySetResult(shot);
        }

        Service.Changed += Look;
        Look(Service.Current);
        try
        {
            return await found.Task.InTimeAsync(what);
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException($"{error.Message}. It stays at {Service.Current}, after {string.Join(", ", Calls.All)}");
        }
        finally
        {
            Service.Changed -= Look;
        }
    }

    public Task<Snapshot> UntilAsync<TState>() where TState : ConnectionState => UntilAsync(shot => shot.State is TState, typeof(TState).Name);

    /// <summary>
    /// Until it is connected for this many times. The count of the engines does not tell: a new one starts a moment before the
    /// old connection stops being shown.
    /// </summary>
    public Task<Snapshot> UntilConnectedAsync(int times) =>
        UntilAsync(shot => shot.State is ConnectionState.Connected && States.Count(state => state == nameof(ConnectionState.Connected)) == times);

    /// <summary>
    /// Until the tunnel carries again after it was away. What is shown comes a moment behind the helper, so without the count
    /// the tunnel from before would be taken for the next one.
    /// </summary>
    /// <param name="shown">How much was shown before the tunnel was touched.</param>
    /// <param name="step">How many seconds of the fake time go by each time.</param>
    public async Task<Snapshot> UntilTunnelIsBackAsync(int shown, double step = 0)
    {
        // Only out of one list. What is current now can be the tunnel from before, and a moment later the list says that it is away.
        Snapshot[] news = [];
        await RunUntilAsync(
            _ => (news = Shown[shown..]).Any(old => old.Tunnel == TunnelCarrying.No) && news[^1] is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes },
            step);
        return news[^1];
    }

    /// <summary>Lets the fake time run until something is so. For what needs many timers one after the other.</summary>
    public async Task<Snapshot> RunUntilAsync(Func<Snapshot, bool> isIt, double step = 1, int most = 300)
    {
        for (var steps = 0; steps < most; steps++)
        {
            if (Service.Current is var shot && isIt(shot)) return shot;
            Time.Advance(TimeSpan.FromSeconds(step));
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"Not in {most * step} seconds. It stays at {Service.Current}, after {string.Join(", ", Calls.All)}");
    }

    /// <summary>Lets the fake time run in small steps, to see that something does not happen.</summary>
    public async Task RunForAsync(double seconds)
    {
        for (var end = Time.GetUtcNow().AddSeconds(seconds); Time.GetUtcNow() < end; await Task.Delay(1, TestContext.Current.CancellationToken))
        {
            Time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    public Task ConnectAsync(ConnectionRequest? request = null) => Service.ConnectAsync(request ?? Request).InTimeAsync();

    /// <summary>The answer to other wishes, which can take until the user has answered a question.</summary>
    public Task<Reason?> ApplyAsync(ConnectionRequest request) => Service.ApplyAsync(request).InTimeAsync();

    public Task DisconnectAsync() => Service.DisconnectAsync().InTimeAsync();

    public async Task<Snapshot> ConnectedAsync(ConnectionRequest? request = null)
    {
        await ConnectAsync(request);
        return await UntilAsync<ConnectionState.Connected>();
    }

    /// <summary>Connects and waits for the end by itself.</summary>
    public async Task<Reason> FailedAsync(ConnectionRequest? request = null)
    {
        await ConnectAsync(request);
        return await FailureAsync();
    }

    public async Task<Reason> FailureAsync() =>
        ((ConnectionState.Failed)(await UntilAsync<ConnectionState.Failed>()).State).Report.Main;

    public async ValueTask DisposeAsync()
    {
        await Service.DisposeAsync().AsTask().InTimeAsync();
        if (Interlocked.Exchange(ref _isDeleted, true)) return;
        Directory.Delete(_folder, recursive: true);
    }

    private async Task<EnginePlace> PrepareFilesAsync(CancellationToken cancel)
    {
        await OnFiles(cancel);
        Interlocked.Increment(ref _filesInUse);
        return new EnginePlace(new EngineFolders("engines"), new Lease(() => Interlocked.Decrement(ref _filesInUse)));
    }

    private async Task<CheckResult> CheckTrafficAsync(int port, CancellationToken cancel)
    {
        Calls.Add("check traffic");
        var problem = await OnCheck(cancel);
        return new CheckResult(problem, problem is null ? AddressSeen : null);
    }

    private async Task RenewAsync(int port, string? country, CancellationToken connectionEnds)
    {
        Renewals.Enqueue((port, country));
        IsRenewing = true;
        try
        {
            await HangAsync(connectionEnds);
        }
        finally
        {
            IsRenewing = false;
        }
    }

    private Task<bool> AnybodyAnswersAsync(UpstreamProxy? proxy, CancellationToken cancel)
    {
        WaysToInternet.Enqueue(proxy);
        return OnInternet(cancel);
    }

    private Task<BridgeTestResult> TestBridgesAsync(BridgeTestOrder order, CancellationToken cancel)
    {
        Calls.Add("test bridges");
        return OnTest(order, cancel);
    }

    private RoutingPlan PlanTunnel(TunnelNeeds needs)
    {
        TunnelNeeds.Enqueue(needs);
        if (TunnelProblem is not null) throw new ReasonException(TunnelProblem);
        var tor = new IPEndPoint(IPAddress.Loopback, needs.Request.Expert.SocksPort);
        return new RoutingPlan(
            needs.Request.Coverage is Coverage.WholeComputer ? TrafficPath.Tor : TrafficPath.Direct, tor, null, TunnelApps, TunnelSites, [], needs.WithSnowflake, [],
            new NamePlan(tor, needs.EndingsAtHome, needs.EngineNames), new TunnelCheck("check.example", 443, "check"), needs.Request.AllowHomeNetwork, 0, needs.Request.Expert.Tunnel);
    }

    private Task<TunnelCarrying> CheckTunnelAsync(RoutingPlan plan, ITorSession? tor, CancellationToken cancel)
    {
        Calls.Add("check tunnel");
        return OnTunnelCheck(cancel);
    }

    private sealed class Lease(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
