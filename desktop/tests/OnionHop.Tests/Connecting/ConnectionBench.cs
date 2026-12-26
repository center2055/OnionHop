using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>A connection service among fakes, and a list of everything it has shown.</summary>
internal sealed class ConnectionBench : IAsyncDisposable
{
    /// <summary>Only so that a broken test ends. Nothing here waits for real time.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly ConcurrentQueue<Snapshot> _shown = new();

    /// <param name="systemProxy">Instead of the fake one.</param>
    public ConnectionBench(ISystemProxy? systemProxy = null)
    {
        Engine = new FakeTorEngine(Calls);
        Proxy = new FakeSystemProxy(Calls);
        Service = new ConnectionService(new ConnectionParts(Engine, systemProxy ?? Proxy, CheckTrafficAsync, Time, Log.Enqueue));
        Service.Changed += _shown.Enqueue;
    }

    public static ConnectionRequest Request { get; } = new(
        new Coverage.Browser(),
        new BridgeChoice(BridgePolicy.Automatic, null, [], [], ViaAmpCache: false, Country: null),
        new RouteChoice(null, null),
        TorEngineKind.Classic,
        Block: false,
        Share: null,
        UpstreamProxy: null,
        Sites: [],
        new ExpertOptions(9050, 9080, null, new TorOptions(null, null, 10, []), new TunnelOptions(StackKind.Mixed, null, true, true)));

    public CallLog Calls { get; } = new();

    public ConcurrentQueue<string> Log { get; } = new();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));

    public FakeTorEngine Engine { get; }

    public FakeSystemProxy Proxy { get; }

    public Func<CancellationToken, Task<Reason?>> OnCheck { get; set; } = _ => Task.FromResult<Reason?>(null);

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

    /// <summary>Waits as a hanging program does: only a cancel ends it.</summary>
    public static async Task<Reason?> HangAsync(CancellationToken cancel)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancel);
        return null;
    }

    public async Task<Snapshot> UntilAsync(Func<Snapshot, bool> isIt)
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
            return await found.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
        }
        finally
        {
            Service.Changed -= Look;
        }
    }

    public Task<Snapshot> UntilAsync<TState>() where TState : ConnectionState => UntilAsync(shot => shot.State is TState);

    public Task ConnectAsync(ConnectionRequest? request = null) => Service.ConnectAsync(request ?? Request).WaitAsync(Patience, CancellationToken.None);

    public Task DisconnectAsync() => Service.DisconnectAsync().WaitAsync(Patience, CancellationToken.None);

    public async Task<Snapshot> ConnectedAsync()
    {
        await ConnectAsync();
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

    public async ValueTask DisposeAsync() => await Service.DisposeAsync().AsTask().WaitAsync(Patience, CancellationToken.None);

    private Task<Reason?> CheckTrafficAsync(LocalPorts ports, CancellationToken cancel)
    {
        Calls.Add("check traffic");
        return OnCheck(cancel);
    }
}
