using System.Net;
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

    public Task ConnectAsync(ConnectionRequest request) => _service.ConnectAsync(request);

    public Task DisconnectAsync() => _service.DisconnectAsync();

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
        using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{ports.Socks}") };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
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

        public TorEngineKind Kind => TorEngineKind.Classic;

        public EngineCapabilities Can => EngineCapabilities.None;

        public async Task<ITorSession> StartAsync(EngineStart start, CancellationToken cancel)
        {
            _place ??= await files.PrepareAsync(cancel);
            return await new ClassicTorEngine(new EngineParts(_place.Folders, ChildPrograms.TieToUs, time, log), hasExit: _ => true).StartAsync(start, cancel);
        }

        public void Dispose() => _place?.Dispose();
    }
}
