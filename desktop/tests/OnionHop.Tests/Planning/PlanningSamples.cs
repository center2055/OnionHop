using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Bridges;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Planning;

/// <summary>The files that come with the program, and requests to plan for.</summary>
internal static class PlanningSamples
{
    public static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    public static CountryTable Countries { get; } = CountryTable.Parse(Data.Read("countries.json"));

    public static CircumventionMap TorsMap { get; } = CircumventionMap.Parse(Data.Read("circumvention-map.json"), Now)!;

    /// <summary>Advice for a country nobody lives in, for tests of the built-in order.</summary>
    public static CircumventionMap NoAdvice { get; } = Map("xx", "obfs4");

    /// <summary>More of each kind than one try takes.</summary>
    public static ImmutableArray<BridgeLine> Known { get; } =
    [
        .. from number in Enumerable.Range(20, 14)
           from text in new[] { Sample.Obfs4(number), Sample.WebTunnel(number), Sample.Snowflake(number), Sample.Meek(number), Sample.Plain(number), Sample.Dnstt(number) }
           select Sample.Line(text),
    ];

    /// <summary>The lists that come with the program.</summary>
    public static ImmutableArray<BridgeLine> Bundled { get; } =
        BridgeList.Read(string.Join('\n', new[] { "builtin", "obfs4", "webtunnel", "vanilla" }.Select(name => Data.Read($"bridges/{name}.txt"))));

    public static BridgeChoice Automatic { get; } = new(BridgePolicy.Automatic, null, [], [], false, null);

    public static ConnectionRequest Request(BridgeChoice bridges, TimeSpan? timePerTry = null, RouteChoice? route = null) => new(
        new Coverage.PortOnly(), bridges, route ?? new RouteChoice(null, null), TorEngineKind.Classic, false, null, null, [],
        new ExpertOptions(9050, 8118, timePerTry, new TorOptions(null, null, 10, []), new TunnelOptions(StackKind.Mixed, null, true, true)));

    public static PlanInput Input(string? country, BridgeChoice? choice = null) =>
        new(Request(choice ?? Automatic), country, Countries, NoAdvice, Known, BridgeTestResult.None, NetworkPast.None);

    public static AttemptPlan Planned(this PlanInput input, int seed = 1) => AttemptPlanner.Plan(input, new Random(seed));

    public static IEnumerable<Transport> Kinds(this AttemptPlan plan) => plan.Attempts.Select(attempt => attempt.Way.Transport);

    public static CircumventionMap Map(string country, params string[] kinds) => Map(country, kinds, []);

    public static CircumventionMap Map(string country, string[] kinds, string[] lines)
    {
        var settings = kinds.Select(kind => new { bridges = new { type = kind, source = "bridgedb", bridge_strings = lines } });
        return CircumventionMap.Parse(JsonSerializer.Serialize(new Dictionary<string, object> { [country] = new { settings } }), Now)!;
    }
}
