using System.Collections.Immutable;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Testing;

public enum TestAnswer
{
    /// <summary>The bridge itself has answered, or for Snowflake and meek the way to it.</summary>
    Works,

    Silent,

    /// <summary>
    /// Nobody knows: it was not its turn before the end, there is no program for it, it lies at home, or nothing got out of
    /// this network.
    /// </summary>
    NotAsked,
}

/// <summary>What a test says about one bridge.</summary>
/// <param name="Bridge">The bridge.</param>
/// <param name="Answer">What it did.</param>
/// <param name="Milliseconds">How long the right answer took. Null: there was none.</param>
public sealed record TestedBridge(BridgeLine Bridge, TestAnswer Answer, int? Milliseconds = null)
{
    /// <summary>To keep with an own bridge. Null if the test says nothing about it, then the last result stays.</summary>
    public LastTest? ToKeep(DateTimeOffset now) => Answer == TestAnswer.NotAsked ? null : new LastTest(now, Answer == TestAnswer.Works, Milliseconds);
}

/// <summary>What became of a whole test. What was found before its end is always in here.</summary>
/// <param name="Bridges">One for each bridge, in the order in which they were given.</param>
/// <param name="DeadFronts">Fronts that were asked and gave no right answer.</param>
/// <param name="Problem">
/// What is wrong here and not with the bridges: nothing gets out of this network, the bridge program does not start, has
/// ended, or gets no connection where OnionHop gets one (#74), the proxy lets nobody through (#88), or the clock is wrong.
/// Null: nothing was seen.
/// </param>
public sealed record BridgeTestReport(ImmutableArray<TestedBridge> Bridges, ImmutableHashSet<string> DeadFronts, Reason? Problem)
{
    /// <summary>Some bridges are always dead. This many without a single answer say something about the whole kind.</summary>
    private const int Many = 5;

    /// <summary>If fewer than one in this many answer, the test itself is probably blocked (#74).</summary>
    private const int Share = 5;

    /// <summary>
    /// Whether bridges were not asked because a tunnel has made up the address of their website. That of OnionHop knows the
    /// real ones only of the bridges that it could try when it started, and that of another program may know none.
    /// </summary>
    public bool HasNamesInTunnel { get; init; }

    /// <summary>The fastest one first.</summary>
    public IEnumerable<BridgeLine> Answered => Bridges.Where(tested => tested.Answer == TestAnswer.Works).OrderBy(tested => tested.Milliseconds).Select(tested => tested.Bridge);

    /// <summary>How many said something, or did not although they were asked.</summary>
    public int Asked => Bridges.Count(tested => tested.Answer != TestAnswer.NotAsked);

    /// <summary>
    /// If fewer answer, nobody should give up the others for it: a network can block the test and still let Tor through (#74).
    /// </summary>
    public bool IsDoubtful => Answered.Count() * Share < Asked;

    /// <summary>
    /// What to keep with own bridges, by their identity. As long as something is wrong here, it says nothing about a bridge
    /// that it is silent, and the result from before stays.
    /// </summary>
    public IReadOnlyDictionary<string, LastTest> ToKeep(DateTimeOffset now) => Bridges
        .Where(tested => tested.Answer == TestAnswer.Works || (tested.Answer == TestAnswer.Silent && Problem is null))
        .DistinctBy(tested => tested.Bridge.Identity)
        .ToDictionary(tested => tested.Bridge.Identity, tested => tested.ToKeep(now)!);

    /// <summary>Whether a bridge gave no answer although it was asked.</summary>
    internal bool HasSilent => Bridges.Any(tested => tested.Answer == TestAnswer.Silent);

    /// <summary>For a network that nobody answers in, or not any more. Then silence says nothing about a bridge or a front.</summary>
    internal BridgeTestReport WithoutInternet() => this with
    {
        Bridges = [.. Bridges.Select(tested => tested.Answer == TestAnswer.Silent ? tested with { Answer = TestAnswer.NotAsked } : tested)],
        DeadFronts = [],
        Problem = Problem ?? (Answered.Any() ? null : new Reason(ReasonCode.NothingGetsOut)),
    };

    /// <summary>
    /// What the planner makes its order from. Without a kind in which enough have answered, silence is not believed at all:
    /// it can be the network that blocks the test. What did answer still counts.
    /// </summary>
    internal BridgeTestResult ForPlan()
    {
        var kinds = Bridges.GroupBy(tested => tested.Bridge.Transport).Select(kind => (
            Kind: kind.Key,
            All: kind.Count(),
            Asked: kind.Count(tested => tested.Answer != TestAnswer.NotAsked),
            Answered: kind.Count(tested => tested.Answer == TestAnswer.Works))).ToList();
        ImmutableArray<BridgeLine> answered = [.. Answered];
        if (!kinds.Exists(kind => kind.Answered > 0 && kind.Answered * Share >= kind.Asked)) return BridgeTestResult.None with { Answered = answered, Asked = Asked };

        var silent = kinds.Where(kind => kind.Answered == 0 && kind.Asked > 0 && kind.Asked >= Math.Min(Many, kind.All)).Select(kind => kind.Kind);
        return new BridgeTestResult(answered, silent.ToImmutableHashSet(), DeadFronts) { Asked = Asked };
    }
}
