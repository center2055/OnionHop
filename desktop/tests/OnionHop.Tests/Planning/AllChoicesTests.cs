using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Planning;

/// <summary>Every country with every choice, before and after something was seen in the network.</summary>
public sealed class AllChoicesTests
{
    private static readonly ImmutableArray<BridgeLine> Own =
        [.. new[] { Sample.Obfs4(1), Sample.Snowflake(2), Sample.Meek(3), Sample.WebTunnel(4), Sample.Plain(5), Sample.Dnstt(6) }.Select(Sample.Line)];

    private static readonly ImmutableArray<Transport> Kinds =
        [Transport.Obfs4, Transport.WebTunnel, Transport.Snowflake, Transport.Meek, Transport.Plain, Transport.Dnstt];

    private static readonly ImmutableArray<string> OwnFronts = ["x.example", "y.example"];

    private static readonly ImmutableArray<bool> OffAndOn = [false, true];

    public static TheoryData<string> Places => [.. PlanningSamples.Countries.Codes, "DE", ""];

    [Theory]
    [MemberData(nameof(Places))]
    public void The_choice_of_the_user_holds(string place)
    {
        var country = place.Length == 0 ? null : place;
        var count = 0;
        foreach (var input in Inputs(country))
        {
            var choice = input.Request.Bridges;
            var plan = input.Planned();
            count++;

            var fault = FaultIn(plan, input);
            Assert.True(fault is null, $"{fault}: {place} {choice.Policy} {choice.Kind}, fronts {choice.Fronts.Length}, AMP {choice.ViaAmpCache}, worked {input.Past.Worked}");
        }

        Assert.Equal(512, count);
    }

    /// <summary>What is wrong with the plan. Null: nothing.</summary>
    private static string? FaultIn(AttemptPlan plan, PlanInput input)
    {
        var choice = input.Request.Bridges;
        var kinds = plan.Kinds().ToList();
        var used = plan.Attempts.SelectMany(attempt => attempt.Bridges).ToList();
        var changes = plan.Attempts.Where(attempt => attempt.Way.Origin != BridgeOrigin.TorForCountry).ToList();
        var tors = input.Advice.For(input.Country).SelectMany(advice => advice.Lines).ToHashSet();

        (string Fault, bool IsTrue)[] faults =
        [
            ("Empty without a reason, or a reason beside tries", plan.Attempts.IsEmpty != plan.Problem is not null),
            ("Nothing to try although there are bridges", plan.Attempts.IsEmpty && !(choice.Kind == Transport.Dnstt && choice.Policy == BridgePolicy.OnlyKind)),
            ("dnstt", kinds.Contains(Transport.Dnstt) || used.Exists(line => line.Transport == Transport.Dnstt)),
            ("A try with bridges of another kind", plan.Attempts.Any(attempt => attempt.Bridges.Any(line => line.Transport != attempt.Way.Transport))),
            ("A bridge try without bridges, or the other way round", plan.Attempts.Any(attempt => attempt.Bridges.IsEmpty != (attempt.Way.Transport == Transport.Direct))),
            ("Too many bridges at once", plan.Attempts.Any(attempt => attempt.Bridges.Length > BridgeLimits.PerAttempt)),
            ("Two bridges with the same address", plan.Attempts.Any(attempt => attempt.Bridges.DistinctBy(line => (line.Host, line.Port)).Count() < attempt.Bridges.Length)),
            ("A bridge that Tor refuses", used.Except(PlanningSamples.Known).Any(line => Sample.ProblemOf(line.Raw) is not null)),
            ("No time", plan.Attempts.Any(attempt => attempt.Budget <= TimeSpan.Zero)),
            ("A limit of the user that is not exact", input.Request.Expert.TimePerTry is { } limit && plan.Attempts.Any(attempt => !attempt.BudgetIsExact || attempt.Budget != limit)),
            ("Plain bridges nobody asked for", kinds.Contains(Transport.Plain) && choice.Kind != Transport.Plain && choice.Policy != BridgePolicy.Own),
            ("Direct although a bridge was chosen", kinds.Contains(Transport.Direct) && choice.Policy is BridgePolicy.Always or BridgePolicy.OnlyKind or BridgePolicy.Own),
            ("Direct where it is dangerous", kinds.Contains(Transport.Direct) && plan.Risk == Risk.Severe && choice.Policy != BridgePolicy.Never),
            ("Not only direct", choice.Policy == BridgePolicy.Never && !kinds.SequenceEqual([Transport.Direct])),
            ("Not only the own bridges, or not all of them", choice.Policy == BridgePolicy.Own && !used.ToHashSet().SetEquals(choice.Own.Where(line => line.Transport != Transport.Dnstt))),
            ("Own bridges that were not chosen", choice.Policy != BridgePolicy.Own && used.Exists(line => choice.Own.Contains(line))),
            ("Another kind than the only one", choice.Policy == BridgePolicy.OnlyKind && kinds.Exists(kind => kind != choice.Kind)),
            ("Another kind first", choice.Policy == BridgePolicy.FirstKind && choice.Kind != Transport.Dnstt && kinds[0] != choice.Kind),
            ("The first kind and nothing behind it", choice.Policy == BridgePolicy.FirstKind && kinds.Distinct().Count() < 2),
            ("An own front that is not used", choice.Policy != BridgePolicy.Own && !choice.Fronts.IsEmpty && changes.Exists(attempt => HasFronts(attempt, choice) && attempt.Bridges.Any(line => !line.ContactHosts().All(choice.Fronts.Contains)))),
            ("The AMP cache is not used", choice.Policy != BridgePolicy.Own && choice.ViaAmpCache && changes.Exists(attempt => attempt.Way is { Transport: Transport.Snowflake, ViaAmpCache: false })),
            ("The AMP cache is used without the switch", !choice.ViaAmpCache && (changes.Exists(attempt => attempt.Way.ViaAmpCache) || used.Exists(line => line.UsesAmpCache() && !tors.Contains(line)))),
            ("A bridge of Tor for this country that was changed", plan.Attempts.Any(attempt => attempt.Way.Origin == BridgeOrigin.TorForCountry && !attempt.Bridges.Any(tors.Contains))),
        ];
        return faults.FirstOrDefault(fault => fault.IsTrue).Fault;
    }

    private static bool HasFronts(PlannedAttempt attempt, BridgeChoice choice) =>
        attempt.Way.Transport == Transport.Meek || attempt.Way.Transport == Transport.Snowflake && !choice.ViaAmpCache;

    private static IEnumerable<PlanInput> Inputs(string? country)
    {
        var failed = new NetworkPast(null, ImmutableHashSet.Create([.. Kinds, Transport.Direct]));
        var seen = new BridgeTestResult([.. Own, PlanningSamples.Known[^1]], ImmutableHashSet.Create(Transport.Obfs4), ImmutableHashSet<string>.Empty);
        return
            from policy in Enum.GetValues<BridgePolicy>()
            from kind in policy is BridgePolicy.FirstKind or BridgePolicy.OnlyKind ? Kinds.Select(kind => (Transport?)kind) : [null]
            from fronts in new[] { [], OwnFronts }
            from viaAmpCache in OffAndOn
            from advice in new[] { PlanningSamples.NoAdvice, PlanningSamples.TorsMap }
            from before in new (NetworkPast Past, BridgeTestResult Test, TimeSpan? TimePerTry)[]
            {
                (NetworkPast.None, BridgeTestResult.None, null),
                (failed, seen, TimeSpan.FromSeconds(77)),
                (failed with { Worked = Transport.Direct }, seen, null),
                (NetworkPast.None with { Worked = Transport.Plain }, BridgeTestResult.None, TimeSpan.FromSeconds(77)),
            }
            select PlanningSamples.Input(country) with
            {
                Request = PlanningSamples.Request(
                    new BridgeChoice(policy, kind, Own, fronts, viaAmpCache, country),
                    before.TimePerTry,
                    new RouteChoice(new RelayPin.Country("SE"), new RelayPin.Relay(Sample.Fingerprint))),
                Advice = advice,
                Past = before.Past,
                Test = before.Test,
            };
    }
}
