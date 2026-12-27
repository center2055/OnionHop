using System.Collections.Immutable;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Testing;

internal static class TestChoice
{
    /// <summary>
    /// Which bridges to test before the first try: those of the plan, and behind them more of the same kinds in a new order
    /// each time, so that a dead one can be replaced. Beside own bridges there are never others (#70).
    /// </summary>
    public static ImmutableArray<BridgeLine> For(AttemptPlan plan, PlanInput input, Random random)
    {
        var more = input.Known.ToArray();
        random.Shuffle(more);

        // Of the other kinds only the front is asked, and the plan has already chosen it.
        var kinds = plan.Attempts.Where(attempt => attempt.Way.Origin != BridgeOrigin.Own).Select(attempt => attempt.Way.Transport)
            .Where(kind => kind is Transport.Obfs4 or Transport.WebTunnel or Transport.Plain).ToHashSet();
        return
        [
            .. plan.Attempts.SelectMany(attempt => attempt.Bridges)
                .Concat(more.Where(bridge => kinds.Contains(bridge.Transport) && AttemptPlanner.GetsOut(bridge, input.Request.Expert.Tor)))
                .DistinctBy(bridge => bridge.Identity),
        ];
    }
}
