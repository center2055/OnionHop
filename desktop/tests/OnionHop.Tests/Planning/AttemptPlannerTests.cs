using System.Collections.Immutable;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Planning;

/// <summary>The cases of LadderTest.kt and BridgeSelectorTest.kt of the Android app, and what only this program can choose.</summary>
public sealed class AttemptPlannerTests
{
    private static readonly IReadOnlySet<Transport> None = ImmutableHashSet<Transport>.Empty;

    [Theory]
    [InlineData("IR CN", "WebTunnel Snowflake Obfs4 Meek")]
    [InlineData("TM", "Snowflake Obfs4 Meek WebTunnel")]
    [InlineData("RU BY", "Snowflake WebTunnel Obfs4 Direct")]
    [InlineData("MM", "WebTunnel Obfs4 Snowflake Direct")]
    [InlineData("AZ AE SY KZ UZ TJ", "WebTunnel Snowflake Obfs4 Direct")]
    [InlineData("EG SA VN ET CU", "Obfs4 Snowflake WebTunnel Direct")]
    [InlineData("HK PK TR IN ID BD QA BH OM JO KW IQ VE", "Direct Obfs4 Snowflake WebTunnel")]
    [InlineData("DE MO", "Direct Obfs4 Snowflake WebTunnel")]
    [InlineData("", "Direct Obfs4 Snowflake WebTunnel")]
    public void Tries_the_same_ways_in_the_same_order_as_the_Android_app(string countries, string order) =>
        Assert.All(countries.Split(' '), country => Assert.Equal(order, Order(PlanningSamples.Input(country.Length == 0 ? null : country))));

    [Fact]
    public void Tors_advice_replaces_the_built_in_order_and_keeps_the_built_in_risk() // (3.9)
    {
        var plan = (PlanningSamples.Input("IR") with { Advice = PlanningSamples.Map("ir", "obfs4", "snowflake") }).Planned();

        Assert.Equal(Risk.Severe, plan.Risk);
        Assert.Equal([Transport.Obfs4, Transport.Snowflake, Transport.WebTunnel, Transport.Meek], plan.Kinds());
        Assert.Equal([AttemptOrigin.ForThisCountry, AttemptOrigin.ForThisCountry, AttemptOrigin.General, AttemptOrigin.General], plan.Attempts.Select(attempt => attempt.Origin));
    }

    [Fact]
    public void A_country_that_only_Tor_names_is_not_without_risk()
    {
        var plan = (PlanningSamples.Input("DE") with { Advice = PlanningSamples.Map("de", "webtunnel") }).Planned();

        Assert.Equal(Risk.Moderate, plan.Risk);
        Assert.Equal([Transport.Direct, Transport.WebTunnel, Transport.Obfs4, Transport.Snowflake], plan.Kinds());
        Assert.Equal(TimeSpan.FromSeconds(30), plan.Attempts[0].Budget);
    }

    [Fact]
    public void Each_way_gets_the_time_it_needs()
    {
        Assert.Equal([45, 90, 45, 60], Seconds("IR"));
        Assert.Equal([90, 45, 45, 30], Seconds("RU"));
        Assert.Equal([30, 45, 90, 45], Seconds("TR"));
        Assert.Equal([90, 45, 90, 45], Seconds(null));

        static IEnumerable<double> Seconds(string? country) => PlanningSamples.Input(country).Planned().Attempts.Select(attempt => attempt.Budget.TotalSeconds);
    }

    [Fact]
    public void A_time_limit_of_the_user_is_exact_for_every_way() // (3.9)
    {
        var limit = TimeSpan.FromSeconds(200);
        var plan = (PlanningSamples.Input("RU") with { Request = PlanningSamples.Request(PlanningSamples.Automatic, limit) }).Planned();

        Assert.All(plan.Attempts, attempt => Assert.Equal((limit, true), (attempt.Budget, attempt.BudgetIsExact)));
        Assert.All(PlanningSamples.Input("RU").Planned().Attempts, attempt => Assert.False(attempt.BudgetIsExact));
    }

    [Fact]
    public void A_kind_without_an_answer_moves_back_and_stays_in_the_plan() // (3.9)
    {
        Assert.Equal("Snowflake Obfs4 Meek WebTunnel", Order(Silent("IR", Transport.WebTunnel)));
        Assert.Equal("Obfs4 Snowflake WebTunnel Direct", Order(Silent("RU", Transport.Snowflake, Transport.WebTunnel)));
        Assert.Equal("Snowflake WebTunnel Obfs4 Direct", Order(Silent("RU", Transport.Snowflake, Transport.WebTunnel, Transport.Obfs4)));
    }

    [Fact]
    public void A_bad_test_alone_never_puts_bridges_in_front_of_the_direct_way() =>
        Assert.Equal("Direct Obfs4 WebTunnel Snowflake", Order(Silent(null, Transport.Snowflake)));

    [Fact]
    public void A_kind_that_failed_here_moves_back_and_stays_in_the_plan() // (3.9)
    {
        Assert.Equal("Snowflake Meek WebTunnel Obfs4", Order(Past("IR", null, Transport.Obfs4, Transport.WebTunnel)));
        Assert.Equal("Obfs4 Snowflake WebTunnel Direct", Order(Past(null, null, Transport.Direct)));
        Assert.Equal("WebTunnel Snowflake Obfs4 Meek", Order(Past("IR", null, Enum.GetValues<Transport>())));
    }

    [Fact]
    public void What_worked_here_leads()
    {
        var plan = Past("IR", Transport.Obfs4).Planned();

        Assert.Equal([Transport.Obfs4, Transport.WebTunnel, Transport.Snowflake, Transport.Meek], plan.Kinds());
        Assert.Equal([AttemptOrigin.WorkedHereBefore, AttemptOrigin.ForThisCountry, AttemptOrigin.ForThisCountry, AttemptOrigin.General], plan.Attempts.Select(attempt => attempt.Origin));
        Assert.Equal("Direct Snowflake WebTunnel Obfs4", Order(Past("RU", Transport.Direct)));
        Assert.Equal("WebTunnel Snowflake Obfs4 Meek", Order(Past("IR", Transport.Direct)));
        Assert.Equal("WebTunnel Snowflake Obfs4 Meek", Order(Past("IR", Transport.Plain)));
    }

    [Fact]
    public void Test_failures_and_success_count_together()
    {
        var input = Silent("IR", Transport.WebTunnel) with { Past = new NetworkPast(null, ImmutableHashSet.Create(Transport.Snowflake)) };

        Assert.Equal("Obfs4 Meek WebTunnel Snowflake", Order(input));
        Assert.Equal("WebTunnel Obfs4 Meek Snowflake", Order(input with { Past = input.Past with { Worked = Transport.WebTunnel } }));
    }

    [Fact]
    public void The_direct_way_is_the_last_resort_where_it_is_watched()
    {
        Assert.Equal(AttemptOrigin.LastResort, PlanningSamples.Input("RU").Planned().Attempts[^1].Origin);
        Assert.Equal(AttemptOrigin.General, PlanningSamples.Input("TR").Planned().Attempts[0].Origin);
    }

    [Fact]
    public void Bridges_are_tested_first_only_where_that_helps()
    {
        Assert.True(PlanningSamples.Input("IR").Planned().TestFirst);
        Assert.True(PlanningSamples.Input("RU").Planned().TestFirst);
        Assert.False(PlanningSamples.Input("TR").Planned().TestFirst);
        Assert.False(PlanningSamples.Input(null).Planned().TestFirst);
        Assert.True(PlanningSamples.Input(null, Own(Sample.Obfs4())).Planned().TestFirst);
        Assert.True(PlanningSamples.Input(null, Choice(BridgePolicy.OnlyKind, Transport.Obfs4)).Planned().TestFirst);
        Assert.False(PlanningSamples.Input("IR", Choice(BridgePolicy.Never)).Planned().TestFirst);
    }

    [Theory] // (#70, #89, 3.13)
    [InlineData("DE", Transport.WebTunnel, "WebTunnel Direct Obfs4 Snowflake")]
    [InlineData("IR", Transport.Obfs4, "Obfs4 WebTunnel Snowflake Meek")]
    [InlineData("RU", Transport.Meek, "Meek Snowflake WebTunnel Obfs4 Direct")]
    [InlineData("DE", Transport.Plain, "Plain Direct Obfs4 Snowflake WebTunnel")]
    public void A_chosen_kind_comes_first_or_is_the_only_one(string country, Transport kind, string order)
    {
        // Nothing that was seen before may push it from its place.
        var seen = PlanningSamples.Input(country) with
        {
            Past = new NetworkPast(Transport.Snowflake, ImmutableHashSet.Create(kind)),
            Test = BridgeTestResult.None with { Silent = ImmutableHashSet.Create(kind) },
        };
        var first = (seen with { Request = PlanningSamples.Request(Choice(BridgePolicy.FirstKind, kind)) }).Planned();
        var only = (seen with { Request = PlanningSamples.Request(Choice(BridgePolicy.OnlyKind, kind)) }).Planned();

        Assert.Equal(order, Order(PlanningSamples.Input(country, Choice(BridgePolicy.FirstKind, kind))));
        Assert.Equal((kind, AttemptOrigin.Chosen), (first.Attempts[0].Way.Transport, first.Attempts[0].Origin));
        Assert.Equal((kind, AttemptOrigin.Chosen), (Assert.Single(only.Attempts).Way.Transport, only.Attempts[0].Origin));
    }

    [Theory]
    [InlineData(null, "Obfs4 Snowflake WebTunnel")]
    [InlineData("RU", "Snowflake WebTunnel Obfs4")]
    [InlineData("IR", "WebTunnel Snowflake Obfs4 Meek")]
    public void Always_a_bridge_is_the_same_order_without_the_direct_way(string? country, string order) =>
        Assert.Equal(order, Order(PlanningSamples.Input(country, Choice(BridgePolicy.Always)) with { Past = new NetworkPast(Transport.Direct, None) }));

    [Fact]
    public void Without_bridges_there_is_one_direct_try_with_much_time()
    {
        var attempt = Assert.Single(PlanningSamples.Input("IR", Choice(BridgePolicy.Never)).Planned().Attempts);

        Assert.Equal((Way.Direct, AttemptOrigin.Chosen, TimeSpan.FromSeconds(90)), (attempt.Way, attempt.Origin, attempt.Budget));
    }

    /// <summary>A plan cannot drop a chosen exit without a word if it does not know about it.</summary>
    [Fact]
    public void The_exit_of_the_user_is_no_part_of_a_plan() // (3.12.1, 3.13)
    {
        var pinned = new RouteChoice(new RelayPin.Country("SE"), new RelayPin.Relay(Sample.Fingerprint));
        var input = PlanningSamples.Input("RU");

        var plan = (input with { Request = PlanningSamples.Request(PlanningSamples.Automatic, route: pinned) }).Planned();

        Assert.Equal(input.Planned().Attempts.Select(Told), plan.Attempts.Select(Told));
        Assert.DoesNotContain(new[] { typeof(AttemptPlan), typeof(PlannedAttempt), typeof(Way) }.SelectMany(type => type.GetProperties()),
            property => typeof(RelayPin).IsAssignableFrom(property.PropertyType) || property.PropertyType == typeof(RouteChoice) || property.PropertyType == typeof(ConnectionRequest));

        static string Told(PlannedAttempt attempt) => $"{attempt.Way} {attempt.Origin} {attempt.Budget} {string.Join('|', attempt.Bridges.Select(line => line.Raw))}";
    }

    [Fact]
    public void A_kind_that_has_no_bridge_is_a_reason_and_not_a_try_with_something_else()
    {
        var plan = (PlanningSamples.Input("DE", Choice(BridgePolicy.OnlyKind, Transport.Meek)) with { Known = [Sample.Line(Sample.Obfs4())] }).Planned();

        Assert.Empty(plan.Attempts);
        Assert.Equal(new Reason(ReasonCode.NoBridges), plan.Problem);
        Assert.Equal([Transport.Meek], plan.LeftOut);
    }

    [Fact]
    public void Kinds_without_a_bridge_are_left_out_and_named()
    {
        var plan = (PlanningSamples.Input("IR") with { Known = [Sample.Line(Sample.Obfs4())] }).Planned();

        Assert.Equal([Transport.Obfs4], plan.Kinds());
        Assert.Equal([Transport.WebTunnel, Transport.Snowflake, Transport.Meek], plan.LeftOut);
    }

    [Fact]
    public void The_lists_that_come_with_the_program_have_every_kind_that_is_tried() =>
        Assert.All(PlanningSamples.Countries.Codes.Append(null), country =>
            Assert.Empty((PlanningSamples.Input(country) with { Known = PlanningSamples.Bundled, Advice = PlanningSamples.TorsMap }).Planned().LeftOut));

    /// <summary>Tor uses no bridge on a port that it was told not to use, so such a try would only cost time.</summary>
    [Fact]
    public void Where_only_some_ports_are_open_only_bridges_on_those_are_picked()
    {
        string At(int number, int port) => Sample.Obfs4(number).Replace(":443", $":{port}", StringComparison.Ordinal);
        var known = Enumerable.Range(1, 40).Select(number => Sample.Line(At(number, port: number < 4 ? 443 : 9000 + number))).ToImmutableArray();
        var input = PlanningSamples.Input("AA") with { Known = [.. known, .. PlanningSamples.Known.Where(line => line.Transport != Transport.Obfs4)], Advice = PlanningSamples.Map("aa", ["obfs4"], [At(50, port: 9001), At(51, port: 80)]) };

        var plan = (input with { Request = WithPorts(input.Request, 80, 443) }).Planned();

        Assert.Equal([At(51, port: 80), .. known.Take(3).Select(line => line.Raw)], plan.Attempts[1].Bridges.Select(line => line.Raw).Order(StringComparer.Ordinal).OrderBy(raw => raw.Contains(":443", StringComparison.Ordinal)));
        Assert.Equal([Transport.Direct, Transport.Obfs4, Transport.Snowflake, Transport.WebTunnel], plan.Kinds());
        Assert.Equal([Transport.Obfs4], (input with { Request = WithPorts(input.Request, 1) }).Planned().LeftOut);
        Assert.Equal(BridgeLimits.PerAttempt, input.Planned().Attempts[1].Bridges.Length);
    }

    [Fact]
    public void Own_bridges_are_tried_on_every_port()
    {
        var input = PlanningSamples.Input(null, Own(Sample.Plain()));

        Assert.Equal([Sample.Plain()], Assert.Single((input with { Request = WithPorts(input.Request, 443) }).Planned().Attempts).Bridges.Select(line => line.Raw));
    }

    [Fact]
    public void Own_bridges_are_used_alone_and_unchanged() // (#70, 3.13)
    {
        var text = string.Join('\n', Sample.Snowflake(1), Sample.Obfs4(1), Sample.Plain(1));
        var input = PlanningSamples.Input("RU", Own(text) with { Fronts = ["x.example"], ViaAmpCache = true }) with
        {
            Advice = PlanningSamples.TorsMap,
            Test = new BridgeTestResult([PlanningSamples.Known[0]], None, ImmutableHashSet.Create("a1.example")),
            Past = new NetworkPast(Transport.Direct, None),
        };

        var plan = input.Planned();

        Assert.Equal([Transport.Snowflake, Transport.Obfs4, Transport.Plain], plan.Kinds());
        Assert.Equal(text.Split('\n'), plan.Attempts.SelectMany(attempt => attempt.Bridges).Select(line => line.Raw));
        Assert.All(plan.Attempts, attempt => Assert.Equal((BridgeOrigin.Own, AttemptOrigin.Chosen), (attempt.Way.Origin, attempt.Origin)));
    }

    [Theory] // (#70, 3.13)
    [InlineData("")]
    [InlineData("dnstt")]
    public void Own_bridges_that_cannot_be_used_are_the_reason_shown(string kind)
    {
        var plan = PlanningSamples.Input("DE", Own(kind.Length == 0 ? "" : Sample.Dnstt())).Planned();

        Assert.Empty(plan.Attempts);
        Assert.Equal(ReasonCode.OwnBridgesInvalid, plan.Problem?.Code);
        Assert.True(ReasonTable.Of(ReasonCode.OwnBridgesInvalid).EndsTries);
        Assert.Equal(kind.Length > 0, plan.Problem?.Detail?.Contains("dnstt", StringComparison.Ordinal) ?? false);
    }

    [Fact]
    public void Many_own_bridges_all_get_a_try_and_the_kinds_take_turns()
    {
        var own = Enumerable.Range(1, 30).Select(Sample.Obfs4).Concat(Enumerable.Range(1, 13).Select(Sample.WebTunnel)).Append(Sample.Plain()).ToList();

        var plan = PlanningSamples.Input(null, Own(string.Join('\n', own))).Planned();

        Assert.Equal([Transport.Obfs4, Transport.WebTunnel, Transport.Obfs4, Transport.WebTunnel, Transport.Obfs4, Transport.Plain], plan.Kinds());
        Assert.Equal([12, 12, 12, 1, 6, 1], plan.Attempts.Select(attempt => attempt.Bridges.Length));
        Assert.Equal(own.Order(), plan.Attempts.SelectMany(attempt => attempt.Bridges).Select(line => line.Raw).Order());
    }

    /// <summary>Tor would keep only one of them and say nothing, and the addresses of Snowflake bridges are made up.</summary>
    [Fact]
    public void Two_own_bridges_with_the_same_address_get_a_try_each()
    {
        var lines = Enumerable.Range(1, 2).Select(number => $"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker{number}.example/").ToList();

        var plan = PlanningSamples.Input(null, Own(string.Join('\n', lines))).Planned();

        Assert.Equal(2, plan.Attempts.Length);
        Assert.Equal(lines, plan.Attempts.Select(attempt => Assert.Single(attempt.Bridges).Raw).Order());
    }

    [Fact]
    public void Own_plain_bridges_come_behind_all_that_hide_Tor()
    {
        var mixed = PlanningSamples.Input(null, Own($"{Sample.Plain()}\n{Sample.Obfs4()}\n{Sample.WebTunnel()}"));
        var plain = PlanningSamples.Input(null, Own(Sample.Plain()));

        Assert.Equal("Obfs4 WebTunnel Plain", Order(mixed));
        Assert.Equal("Obfs4 WebTunnel Plain", Order(mixed with { Past = new NetworkPast(Transport.Plain, None) }));
        Assert.Equal("WebTunnel Obfs4 Plain", Order(mixed with { Past = new NetworkPast(null, ImmutableHashSet.Create(Transport.Obfs4)) }));
        Assert.Equal("Obfs4 WebTunnel Plain", Order(mixed with { Past = new NetworkPast(null, ImmutableHashSet.Create(Transport.Obfs4, Transport.WebTunnel)) }));
        Assert.Equal("Plain", Order(plain));
    }

    [Fact]
    public void Tors_bridges_for_the_country_go_in_first_then_those_that_answered()
    {
        var known = Enumerable.Range(30, 40).Select(number => Sample.Line(Sample.Obfs4(number))).ToImmutableArray();
        var input = PlanningSamples.Input("AA", Choice(BridgePolicy.OnlyKind, Transport.Obfs4)) with
        {
            Advice = PlanningSamples.Map("aa", ["obfs4"], [Sample.Obfs4(1), Sample.Obfs4(2)]),
            Known = known,
            Test = BridgeTestResult.None with { Answered = [known[7], Sample.Line(Sample.Obfs4(99)), known[3]] },
        };

        var attempt = Assert.Single(input.Planned().Attempts);

        Assert.Equal([Sample.Obfs4(1), Sample.Obfs4(2), known[7].Raw, known[3].Raw], attempt.Bridges.Take(4).Select(line => line.Raw));
        Assert.Equal(BridgeLimits.PerAttempt, attempt.Bridges.Distinct().Count());
        Assert.Subset(known.ToHashSet(), attempt.Bridges.Skip(2).ToHashSet());
        Assert.Equal(new Way(Transport.Obfs4, BridgeOrigin.TorForCountry), attempt.Way);
        Assert.NotEqual(attempt.Bridges, input.Planned(seed: 2).Attempts[0].Bridges);
        Assert.Equal(attempt.Bridges, input.Planned(seed: 1).Attempts[0].Bridges);
    }

    /// <summary>All dead at once would be the same try again.</summary>
    [Fact]
    public void One_try_has_one_bridge_for_each_address()
    {
        var tors = $"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker.example/ fronts=a.example,b.example";
        var input = PlanningSamples.Input("AA", Choice(BridgePolicy.OnlyKind, Transport.Snowflake)) with
        {
            Advice = PlanningSamples.Map("aa", ["snowflake"], [tors]),
            Known = [Sample.Line($"snowflake 192.0.2.3:80 {Sample.Fingerprint} url=https://broker.example/ fronts=c.example")],
        };

        Assert.Equal([tors], Assert.Single(input.Planned().Attempts).Bridges.Select(line => line.Raw));

        var tested = input with { Test = BridgeTestResult.None with { DeadFronts = ImmutableHashSet.Create("a.example") } };
        Assert.Equal(["b.example"], Assert.Single(Assert.Single(tested.Planned().Attempts).Bridges).ContactHosts());
    }

    /// <summary>The address in a webtunnel line is made up, and lists have the same bridge with several of them.</summary>
    [Fact]
    public void The_same_bridge_never_gets_two_places()
    {
        string At(int address) => Sample.WebTunnel().Replace("::1]", $"::{address}]", StringComparison.Ordinal);
        var known = PlanningSamples.Input("AA", Choice(BridgePolicy.OnlyKind, Transport.WebTunnel)) with
        {
            Advice = PlanningSamples.Map("aa", ["webtunnel"], [At(1)]),
            Known = [Sample.Line(At(2)), Sample.Line(At(3))],
        };
        var own = PlanningSamples.Input(null, PlanningSamples.Automatic with { Policy = BridgePolicy.Own, Own = [Sample.Line(At(1)), Sample.Line(At(1))] });

        Assert.Equal([At(1)], Assert.Single(known.Planned().Attempts).Bridges.Select(line => line.Raw));
        Assert.Equal([At(1)], Assert.Single(own.Planned().Attempts).Bridges.Select(line => line.Raw));
    }

    [Fact]
    public void Own_fronts_and_Tors_own_lines_get_a_try_each() // (#93, 3.9, 3.13)
    {
        var tors = Sample.Snowflake(1);
        var input = PlanningSamples.Input("AA", PlanningSamples.Automatic with { Fronts = ["x.example", "y.example", "no name"] }) with { Advice = PlanningSamples.Map("aa", ["snowflake"], [tors]) };

        var tries = input.Planned().Attempts.Where(attempt => attempt.Way.Transport == Transport.Snowflake).ToList();

        Assert.Equal([new Way(Transport.Snowflake, BridgeOrigin.Known), new Way(Transport.Snowflake, BridgeOrigin.TorForCountry)], tries.Select(attempt => attempt.Way));
        Assert.All(tries[0].Bridges, line => Assert.Equal(["x.example", "y.example"], line.ContactHosts().Order()));
        Assert.Equal([tors], tries[1].Bridges.Select(line => line.Raw));
    }

    [Fact]
    public void Own_fronts_count_also_for_the_kinds_that_OnionHop_picks_and_only_for_those_with_fronts()
    {
        var plan = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Fronts = ["x.example"] }).Planned();

        Assert.Equal([Transport.WebTunnel, Transport.Snowflake, Transport.Obfs4, Transport.Meek], plan.Kinds());
        Assert.All([plan.Attempts[1], plan.Attempts[3]], attempt => Assert.Equal(["x.example"], attempt.Bridges.SelectMany(line => line.ContactHosts()).Distinct()));
        Assert.All([plan.Attempts[0], plan.Attempts[2]], attempt => Assert.Subset(PlanningSamples.Known.ToHashSet(), attempt.Bridges.ToHashSet()));
    }

    [Fact]
    public void Own_fronts_that_are_no_names_change_nothing()
    {
        var plan = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Fronts = ["no name", "192.0.2.1"] }).Planned();

        Assert.Equal([Transport.WebTunnel, Transport.Snowflake, Transport.Obfs4, Transport.Meek], plan.Kinds());
        Assert.Subset(PlanningSamples.Known.ToHashSet(), plan.Attempts.SelectMany(attempt => attempt.Bridges).ToHashSet());
    }

    [Fact]
    public void The_AMP_switch_changes_Snowflake_and_wins_over_own_fronts() // (#45, #71, 3.9)
    {
        var plan = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Fronts = ["x.example"], ViaAmpCache = true }).Planned();

        var snowflake = plan.Attempts.Single(attempt => attempt.Way.Transport == Transport.Snowflake);
        Assert.True(snowflake.Way.ViaAmpCache);
        Assert.All(snowflake.Bridges, line => Assert.Equal(["www.google.com"], line.ContactHosts()));
        Assert.All(plan.Attempts.Where(attempt => attempt != snowflake), attempt => Assert.False(attempt.Way.ViaAmpCache));
        Assert.Equal(["x.example"], plan.Attempts.Single(attempt => attempt.Way.Transport == Transport.Meek).Bridges.SelectMany(line => line.ContactHosts()).Distinct());
    }

    [Fact]
    public void A_try_tells_which_names_its_bridge_program_looks_up()
    {
        var plan = PlanningSamples.Input(null, Own($"{Sample.Snowflake(1)}\n{Sample.Snowflake(2)}\n{Sample.Obfs4()}")).Planned();

        Assert.Equal(["a1.example", "a2.example", "b1.example", "b2.example", "stun1.example", "stun2.example"], plan.Attempts[0].NamesToLookUp.Order());
        Assert.Empty(plan.Attempts[1].NamesToLookUp);
    }

    [Fact]
    public void A_choice_of_a_kind_without_the_kind_is_a_fault_of_the_program() =>
        Assert.Throws<ArgumentException>(() => PlanningSamples.Input(null, Choice(BridgePolicy.OnlyKind)).Planned());

    private static string Order(PlanInput input) => string.Join(' ', input.Planned().Kinds());

    private static PlanInput Silent(string? country, params Transport[] kinds) =>
        PlanningSamples.Input(country) with { Test = BridgeTestResult.None with { Silent = kinds.ToImmutableHashSet() } };

    private static PlanInput Past(string? country, Transport? worked, params Transport[] failed) =>
        PlanningSamples.Input(country) with { Past = new NetworkPast(worked, failed.ToImmutableHashSet()) };

    private static ConnectionRequest WithPorts(ConnectionRequest request, params ImmutableArray<int> ports) =>
        request with { Expert = request.Expert with { Tor = request.Expert.Tor with { AllowedPorts = ports } } };

    private static BridgeChoice Choice(BridgePolicy policy, Transport? kind = null) => PlanningSamples.Automatic with { Policy = policy, Kind = kind };

    private static BridgeChoice Own(string text) => PlanningSamples.Automatic with { Policy = BridgePolicy.Own, Own = BridgeList.Read(text) };
}
