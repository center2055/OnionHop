using System.Collections.Immutable;
using OnionHop.App.Home;
using OnionHop.App.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Relays;
using OnionHop.Tunnel;

namespace OnionHop.App.Tests.Start;

/// <summary>Connects to nothing. The test says which state comes next.</summary>
internal sealed class FakeConnection : IConnection
{
    private Action<Snapshot>? _changed;

    public event Action<Snapshot>? Changed
    {
        add
        {
            BeforeSomeoneListens?.Invoke();
            _changed += value;
        }

        remove => _changed -= value;
    }

    /// <summary>What happens in the moment before the next listener is there.</summary>
    public Action? BeforeSomeoneListens { get; set; }

    public Snapshot Current { get; private set; } = Snapshot.Off;

    /// <summary>What was asked for, in the order in which it came.</summary>
    public List<string> Calls { get; } = [];

    public ConnectionRequest? Request { get; private set; }

    /// <summary>Why it does not even begin to connect. Null: it does.</summary>
    public Reason? Refusal { get; set; }

    /// <summary>Why it goes on without a change of the settings. Null: it takes it.</summary>
    public Func<ConnectionRequest, Reason?> WhyNot { get; set; } = _ => null;

    /// <summary>How long it takes until everything is undone.</summary>
    public Task Undoing { get; set; } = Task.CompletedTask;

    /// <summary>How long it takes to take away what a crash has left.</summary>
    public Task CleaningUp { get; set; } = Task.CompletedTask;

    /// <summary>Why something is still left after a repair. Null: nothing is.</summary>
    public Reason? NotRepaired { get; set; }

    /// <summary>What Windows and the user say to Tor-only mode. The test ends the waiting.</summary>
    public Func<Task<Reason?>> OnTorOnly { get; set; } = () => Task.FromResult<Reason?>(null);

    /// <summary>What becomes of the wish for a new route.</summary>
    public RouteNews NewRoute { get; set; } = RouteNews.Taken;

    public bool HasSystemProxy { get; set; } = true;

    /// <summary>What Tor says when it is asked for bridges. The test ends the waiting.</summary>
    public Func<CancellationToken, Task<TorsAnswer?>> OnAskTor { get; set; } = _ => Task.FromResult<TorsAnswer?>(new TorsAnswer.NoAnswer(null));

    public LoadResult? Lists { get; set; } = LoadResult.Loaded;

    /// <summary>Whom a search can ask.</summary>
    public ImmutableArray<BridgeLine> Public { get; set; } = [];

    /// <summary>The scan that runs, or the last one. The test says what the bridges answer.</summary>
    public FakeScan? Scan { get; private set; }

    /// <summary>What Tor says when it is asked for its relays. Nothing, as long as a test does not say otherwise.</summary>
    public Func<CancellationToken, Task<RelayList?>> OnReadRelays { get; set; } = _ => Task.FromResult<RelayList?>(null);

    public void Tell(ConnectionState state) => Tell(Current with { State = state });

    public void Tell(Snapshot snapshot)
    {
        Current = snapshot with { Version = Current.Version + 1 };
        _changed?.Invoke(Current);
    }

    public Task ConnectAsync(ConnectionRequest request)
    {
        ObjectDisposedException.ThrowIf(Calls.Contains("undo"), this);
        Calls.Add("connect");
        Request = request;
        return Refusal is null ? Task.CompletedTask : Task.FromException(new ReasonException(Refusal));
    }

    public Task<Reason?> ApplyAsync(ConnectionRequest request)
    {
        Calls.Add("apply");
        Request = request;
        return Task.FromResult(WhyNot(request));
    }

    public Task<RouteNews> TakeNewRouteAsync(AppMatcher? app = null)
    {
        Calls.Add(app is null ? "new route" : $"new route for {app.Value}");
        return Task.FromResult(NewRoute);
    }

    public Task<Reason?> SetTorOnlyAsync(bool isOn, CancellationToken cancel)
    {
        Calls.Add(isOn ? "Tor-only on" : "Tor-only off");
        return OnTorOnly();
    }

    public Task<Reason?> ReleaseTrafficAsync()
    {
        Calls.Add("release");
        return Task.FromResult<Reason?>(null);
    }

    public Task<bool> HasSystemProxyAsync() => Task.FromResult(HasSystemProxy);

    public Task LookAgainAsync()
    {
        Calls.Add("look again");
        return Task.CompletedTask;
    }

    public string? CountryOf(string? chosen) => chosen ?? "DE";

    public Task<TorsAnswer?> AskTorForBridgesAsync(UpstreamProxy? proxy, string? country, CancellationToken cancel)
    {
        Calls.Add($"ask Tor for {country}{(proxy is null ? "" : $" through {proxy.Host}")}");
        return OnAskTor(cancel);
    }

    public Task<LoadResult?> LoadNewListsAsync(UpstreamProxy? proxy, string? country, CancellationToken cancel)
    {
        Calls.Add($"load lists for {country}{(proxy is null ? "" : $" through {proxy.Host}")}");
        return Task.FromResult(Lists);
    }

    public ImmutableArray<BridgeLine> BridgesToSearch(string? country)
    {
        Calls.Add($"search in {country}");
        return Public;
    }

    public Task<BridgeTestReport> TestBridgesAsync(IEnumerable<BridgeLine> bridges, TestLimits limits, UpstreamProxy? proxy, Action<TestedBridge> tell, CancellationToken cancel)
    {
        Calls.Add($"test{(proxy is null ? "" : $" through {proxy.Host}")}");
        Scan = new FakeScan([.. bridges], limits, tell);
        return Scan.Report.WaitAsync(cancel);
    }

    public Task<RelayList?> ReadRelaysAsync(CancellationToken cancel) => OnReadRelays(cancel);

    public Task DisconnectAsync()
    {
        Calls.Add("disconnect");
        return Undoing;
    }

    public Task CleanUpAsync()
    {
        Calls.Add("clean up");
        return CleaningUp;
    }

    public Task<Reason?> RepairAsync()
    {
        Calls.Add("repair");
        return Task.FromResult(NotRepaired);
    }

    public async ValueTask DisposeAsync()
    {
        Calls.Add("undo");
        await Undoing;
        Calls.Add("undone");
    }
}
