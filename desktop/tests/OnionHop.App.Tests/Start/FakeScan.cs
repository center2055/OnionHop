using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Start;

/// <summary>A scan that contacts nobody. The test gives the answers, one after the other or all at once.</summary>
internal sealed class FakeScan(ImmutableArray<BridgeLine> asked, TestLimits limits, Action<TestedBridge> tell)
{
    private readonly TaskCompletionSource<BridgeTestReport> _report = new();
    private readonly List<TestedBridge> _told = [];

    public ImmutableArray<BridgeLine> Asked { get; } = asked;

    public TestLimits Limits { get; } = limits;

    public Task<BridgeTestReport> Report => _report.Task;

    public void Works(int place, int? milliseconds) => Tell(new TestedBridge(Asked[place], TestAnswer.Works, milliseconds));

    public void IsSilent(int place) => Tell(new TestedBridge(Asked[place], TestAnswer.Silent));

    /// <summary>Nobody could ask it, for example because the tunnel has made up the address of its website.</summary>
    public void IsLeftOut(int place) => Tell(new TestedBridge(Asked[place], TestAnswer.NotAsked));

    /// <summary>Those that have said nothing were not asked any more.</summary>
    /// <param name="problem">What is wrong here.</param>
    /// <param name="inTunnel">Because the tunnel stands.</param>
    public void End(Reason? problem = null, bool inTunnel = false) =>
        _report.SetResult(new BridgeTestReport([.. Asked.Select(bridge => _told.Find(tested => tested.Bridge == bridge) ?? new TestedBridge(bridge, TestAnswer.NotAsked))], [], problem) { HasNamesInTunnel = inTunnel });

    private void Tell(TestedBridge tested)
    {
        _told.Add(tested);
        tell(tested);
    }
}
