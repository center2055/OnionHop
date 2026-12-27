using System.Collections.Immutable;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Testing;

/// <summary>
/// Finds out which bridges answer in this network, by going to them without Tor. It is only started by a click or as a part
/// of a connect, never by itself.
/// </summary>
public sealed class BridgeTester
{
    private readonly TestDoor _door;
    private readonly ServerCheck _servers;
    private readonly Func<CancellationToken, Task<BridgeProgram>> _startProgram;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;

    /// <param name="parts">
    /// For the bridge program, which makes the handshake of obfs4: the folders of the EnginePlace, and TieToUs of ChildPrograms.
    /// </param>
    /// <param name="proxy">The proxy of the user.</param>
    public BridgeTester(EngineParts parts, UpstreamProxy? proxy)
        : this(TestDoor.ToInternet(proxy), door => new ServerCheck(door), cancel => BridgeProgram.StartAsync(parts, proxy, cancel), parts.Time, parts.Log)
    {
    }

    internal BridgeTester(TestDoor door, Func<TestDoor, ServerCheck> servers, Func<CancellationToken, Task<BridgeProgram>> startProgram, TimeProvider time, Action<string> log)
    {
        (_door, _servers) = (door, servers(door));
        (_startProgram, _time, _log) = (startProgram, time, log);
    }

    /// <summary>
    /// The test before the first try, if the plan says that it pays off (<see cref="AttemptPlan.TestFirst"/>). It has a time
    /// of its own, so no try gets shorter (3.9). What it finds is for the next look at the plan.
    /// </summary>
    internal Task<BridgeTestReport> TestAsync(AttemptPlan plan, PlanInput input, Random random, CancellationToken cancel) =>
        TestAsync(TestChoice.For(plan, input, random), TestLimits.BeforeConnect, tell: null, cancel);

    /// <summary>
    /// Comes back with everything that was found, also when the time was over before all were asked (#74).
    /// </summary>
    /// <param name="bridges">If there are more than the limits allow, the first ones of each kind are asked.</param>
    /// <param name="limits">How much it may do.</param>
    /// <param name="tell">Gets every bridge as soon as it is clear what it does, for a page. Called by one thread at a time.</param>
    /// <param name="cancel">When the user does not want it any more.</param>
    /// <exception cref="OperationCanceledException">Only when the caller cancels.</exception>
    public async Task<BridgeTestReport> TestAsync(IEnumerable<BridgeLine> bridges, TestLimits limits, Action<TestedBridge>? tell, CancellationToken cancel)
    {
        ImmutableArray<BridgeLine> all = [.. bridges.Distinct()];
        var notes = new TestNotes(all, tell);
        using var limit = new CancellationTokenSource(limits.Time, _time);
        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token);
        Reason? problem;
        var run = new TestRun(_door, _servers, _startProgram, limits.TimeForOne, _time, over.Token);
        await using (run.ConfigureAwait(false)) problem = await run.AskAllAsync(Contact.For(all, limits.MostContacts), limits.EnoughAnswers, notes).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();

        var report = new BridgeTestReport(notes.All, notes.DeadFronts, notes.IsClockWrong ? new Reason(ReasonCode.ClockWrong, "The certificates of all fronts are from another time") : problem);
        _log($"Bridge test: {string.Join(", ", report.Bridges.GroupBy(tested => tested.Bridge.Transport).Select(kind => $"{kind.Key} {kind.Count(tested => tested.Answer == TestAnswer.Works)} of {kind.Count(tested => tested.Answer != TestAnswer.NotAsked)}"))} answered");
        if (report.Problem is not null) _log($"Bridge test: {report.Problem}");
        return report;
    }
}
