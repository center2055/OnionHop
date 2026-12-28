using System.Collections.Immutable;
using OnionHop.App.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;

namespace OnionHop.App.Bridges;

/// <summary>Where a scan stands, or how the last one has ended.</summary>
/// <param name="IsPublic">It asks public bridges and not the list of the user.</param>
/// <param name="Total">How many it could ask.</param>
/// <param name="Tested">How many of them have a result.</param>
/// <param name="Answered">How many of them work.</param>
/// <param name="IsOver">Nothing is asked any more.</param>
/// <param name="IsDoubtful">So few answer that this network may block the test (#74).</param>
/// <param name="HasNamesInTunnel">Bridges were left out, because a tunnel has made up the addresses of their websites.</param>
/// <param name="Problem">What is wrong here, so that the silence of a bridge says nothing. Null: nothing is known.</param>
internal sealed record ScanState(bool IsPublic, int Total, int Tested = 0, int Answered = 0, bool IsOver = false, bool IsDoubtful = false, bool HasNamesInTunnel = false, ReasonCode? Problem = null);

/// <summary>Runs one scan at a time and knows its results before they are stored.</summary>
/// <param name="connection">Asks the bridges.</param>
/// <param name="settings">The proxy of the user.</param>
/// <param name="time">The date of the results.</param>
/// <param name="post">Runs something on the thread of the window, later.</param>
/// <param name="told">Gets the identity of a bridge that has a result now.</param>
internal sealed class BridgeScanner(IConnection connection, Store<AppSettings> settings, TimeProvider time, Action<Action> post, Action<string> told)
{
    /// <summary>Null: it has its turn or waits for it.</summary>
    private Dictionary<string, TestedBridge?> _results = [];

    private CancellationTokenSource? _running;

    public ScanState? State { get; private set; }

    public bool IsRunning => _running is not null;

    public bool IsTesting(OwnBridge bridge) => IsRunning && _results.TryGetValue(bridge.Identity, out var result) && result is null;

    /// <summary>With what this scan has found so far.</summary>
    public OwnBridge Known(OwnBridge bridge) => IsRunning && _results.GetValueOrDefault(bridge.Identity)?.ToKeep(time.GetUtcNow()) is { } test ? bridge with { Test = test } : bridge;

    /// <summary>What was found until then counts.</summary>
    public void Stop() => _running?.Cancel();

    /// <summary>In the scan that runs, or in the last one.</summary>
    public bool HasAnswered(OwnBridge bridge) => _results.GetValueOrDefault(bridge.Identity) is { Answer: TestAnswer.Works };

    /// <param name="bridges">In the order in which they are asked.</param>
    /// <param name="limits">How much it may do.</param>
    /// <param name="isPublic">See <see cref="ScanState.IsPublic"/>.</param>
    /// <returns>What to keep, by the identity of the bridge.</returns>
    public async Task<IReadOnlyDictionary<string, LastTest>> RunAsync(ImmutableArray<BridgeLine> bridges, TestLimits limits, bool isPublic)
    {
        using var running = new CancellationTokenSource();
        (_running, _results) = (running, bridges.DistinctBy(bridge => bridge.Identity).ToDictionary(bridge => bridge.Identity, _ => (TestedBridge?)null));
        State = new ScanState(isPublic, _results.Count);
        try
        {
            var report = await connection.TestBridgesAsync(bridges, limits, RequestFrom.ProxyOf(settings.Current), tested => post(() => Take(tested)), running.Token);
            foreach (var tested in report.Bridges) _results[tested.Bridge.Identity] = tested;
            State = State with { Tested = report.Asked, Answered = report.Answered.Count(), IsOver = true, IsDoubtful = report.IsDoubtful, HasNamesInTunnel = report.HasNamesInTunnel, Problem = report.Problem?.Code };
            return report.ToKeep(time.GetUtcNow());
        }
        catch (ReasonException error)
        {
            State = State with { IsOver = true, Problem = error.Reason.Code };
            return ImmutableDictionary<string, LastTest>.Empty;
        }
        catch (OperationCanceledException)
        {
            State = State with { IsOver = true };
            return CertainOnes();
        }
        finally
        {
            _running = null;
        }
    }

    private void Take(TestedBridge tested)
    {
        if (!IsRunning) return;
        _results[tested.Bridge.Identity] = tested;
        State = State! with { Tested = State.Tested + (tested.Answer == TestAnswer.NotAsked ? 0 : 1), Answered = State.Answered + (tested.Answer == TestAnswer.Works ? 1 : 0) };
        told(tested.Bridge.Identity);
    }

    /// <summary>
    /// After a stop nobody has looked whether there is a network at all, or whether a firewall holds back the bridge program.
    /// So a silent bridge only counts beside one of its kind that answers. Who was not asked keeps the last result.
    /// </summary>
    private Dictionary<string, LastTest> CertainOnes()
    {
        var found = _results.Values.OfType<TestedBridge>().ToList();
        var alive = found.Where(tested => tested.Answer == TestAnswer.Works).Select(tested => tested.Bridge.Transport).ToHashSet();
        return found.Where(tested => tested.Answer != TestAnswer.NotAsked && alive.Contains(tested.Bridge.Transport)).ToDictionary(tested => tested.Bridge.Identity, tested => tested.ToKeep(time.GetUtcNow())!);
    }
}
