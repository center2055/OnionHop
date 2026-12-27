using OnionHop.App.Home;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Platform;
using OnionHop.Platform.Proxy;

namespace OnionHop.App.Start;

/// <summary>The connection with the real Tor and the real proxy of this system. All that the app knows about its parts stands here.</summary>
internal sealed class RealConnection : IConnection
{
    private readonly SystemProxy _proxy;
    private readonly PreparedEngine _engine;
    private readonly ConnectionService _service;

    public RealConnection(bool isPreview, TimeProvider time, Action<string> log)
    {
        // The note about the old proxy lies in one place for all kinds of OnionHop, so each can clean up after the others.
        _proxy = SystemProxy.OfThisComputer(ProgramsFolder.Of(preview: false), time);
        _engine = new PreparedEngine(new RuntimeFiles(AppContext.BaseDirectory, ProgramsFolder.Of(isPreview), time, log), time, log);
        _service = new ConnectionService(new ConnectionParts(_engine, _proxy, CheckAsync, time, log));
    }

    public event Action<Snapshot>? Changed
    {
        add => _service.Changed += value;
        remove => _service.Changed -= value;
    }

    public Snapshot Current => _service.Current;

    /// <exception cref="ReasonException">It asks for something that this connection cannot do.</exception>
    public async Task ConnectAsync(ConnectionRequest request)
    {
        try
        {
            await _service.ConnectAsync(request);
        }
        catch (NotSupportedException error)
        {
            throw new ReasonException(new Reason(request.Coverage is Coverage.SomeApps or Coverage.WholeComputer ? ReasonCode.HelperDidNotStart : ReasonCode.NoBridges, error.Message));
        }
    }

    /// <summary>The service takes the new wishes, or does nothing while it cannot. It never lets anything out meanwhile.</summary>
    public async Task<Reason?> ApplyAsync(ConnectionRequest request)
    {
        try
        {
            await ConnectAsync(request);
            return null;
        }
        catch (ReasonException error)
        {
            return error.Reason;
        }
    }

    public Task<RouteNews> TakeNewRouteAsync() => _engine.TakeNewRouteAsync();

    public Task DisconnectAsync() => _service.DisconnectAsync();

    /// <summary>There is no tunnel yet, so nothing else can be blocked.</summary>
    public async Task<Reason?> ReleaseTrafficAsync()
    {
        await _service.DisconnectAsync();
        return null;
    }

    public Task<bool> HasSystemProxyAsync() => _proxy.IsThereAsync();

    public Task CleanUpAsync() => _proxy.RestoreAsync();

    public async ValueTask DisposeAsync()
    {
        await _service.DisposeAsync();
        _proxy.Dispose();
        _engine.Dispose();
    }

    /// <summary>One page through Tor. That Tor says it is ready does not prove that anything comes through (#98).</summary>
    private static async Task<Reason?> CheckAsync(LocalPorts ports, CancellationToken cancel)
    {
        using var client = new HttpClient(TorWeb.Open(ports.Socks)) { Timeout = TimeSpan.FromSeconds(30) };
        for (var tries = 0; tries < 3; tries++)
        {
            try
            {
                using var answer = await client.GetAsync(new Uri("https://check.torproject.org/api/ip"), cancel);
                if (answer.IsSuccessStatusCode) return null;
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                // One exit in many does not work. The next request can take another one.
            }
        }

        return new Reason(ReasonCode.NoTraffic);
    }

    /// <summary>Puts the programs into place before the first start. The window does not wait for that.</summary>
    private sealed class PreparedEngine(RuntimeFiles files, TimeProvider time, Action<string> log) : ITorEngine, IDisposable
    {
        private EnginePlace? _place;
        private ITorSession? _session;

        public TorEngineKind Kind => TorEngineKind.Classic;

        public EngineCapabilities Can => EngineCapabilities.None;

        public async Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel)
        {
            _place ??= await files.PrepareAsync(cancel);
            _session = await new ClassicTorEngine(new EngineParts(_place.Folders, ChildPrograms.TieToUs, time, log), hasExit: _ => true).StartAsync(start, cancel);
            return _session;
        }

        public async Task<RouteNews> TakeNewRouteAsync() => _session is not { Exited.IsCompleted: false } session ? RouteNews.None
            : await session.TakeNewRouteAsync(CancellationToken.None) is null ? RouteNews.Taken : RouteNews.Refused;

        public void Dispose() => _place?.Dispose();
    }
}
