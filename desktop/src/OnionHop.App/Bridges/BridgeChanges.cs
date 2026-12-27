using OnionHop.Core.Bridges;
using OnionHop.Core.Settings;

namespace OnionHop.App.Bridges;

/// <summary>What the buttons do to the list. All of it finds a bridge by its identity, never by its place.</summary>
internal static class BridgeChanges
{
    public static HashSet<string> Identities(this IEnumerable<OwnBridge> bridges) => [.. bridges.Select(bridge => bridge.Identity)];

    public static OwnBridges WithTests(this OwnBridges list, IReadOnlyDictionary<string, LastTest> tests) =>
        list.Each(bridge => tests.TryGetValue(bridge.Identity, out var test) ? bridge with { Test = test } : bridge);

    public static OwnBridges Switched(this OwnBridges list, IReadOnlySet<string> which, bool isOn) =>
        list.Each(bridge => which.Contains(bridge.Identity) ? bridge with { IsOn = isOn } : bridge);

    /// <summary>These are used and no others. The others stay in the list (#70).</summary>
    public static OwnBridges Only(this OwnBridges list, IReadOnlySet<string> which) => list.Each(bridge => bridge with { IsOn = which.Contains(bridge.Identity) });

    public static OwnBridges Without(this OwnBridges list, IReadOnlySet<string> which) => list.With(list.All.Where(bridge => !which.Contains(bridge.Identity)));

    /// <summary>In the same place. A test says nothing about another line.</summary>
    public static OwnBridges Replaced(this OwnBridges list, string identity, OwnBridge by) =>
        list.Each(bridge => bridge.Identity != identity ? bridge : by with { IsOn = bridge.IsOn, Test = bridge.Text == by.Text ? bridge.Test : null });

    private static OwnBridges Each(this OwnBridges list, Func<OwnBridge, OwnBridge> change) => list.With(list.All.Select(change));
}

/// <summary>Takes one change of the list back. What came into it since then, and what tests have found, stays.</summary>
/// <param name="Before">The list before the change.</param>
/// <param name="After">The list after it.</param>
/// <param name="Way">What Home used before. Null: the change has not touched that.</param>
internal sealed record Undo(OwnBridges Before, OwnBridges After, BridgeUse? Way)
{
    public OwnBridges In(OwnBridges now)
    {
        var tests = now.All.Where(bridge => bridge.Test is not null).ToDictionary(bridge => bridge.Identity, bridge => bridge.Test!);
        return now.With(Before.All.Concat(now.All.ExceptBy(After.All.Identities(), bridge => bridge.Identity))).WithTests(tests);
    }
}
