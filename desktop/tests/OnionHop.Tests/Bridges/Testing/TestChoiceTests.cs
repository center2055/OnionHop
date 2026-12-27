using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Bridges.Testing;

public sealed class TestChoiceTests
{
    [Fact]
    public void The_bridges_of_the_plan_come_first_and_others_of_their_kinds_behind_them()
    {
        var input = PlanningSamples.Input("IR");
        var plan = input.Planned();
        var chosen = TestChoice.For(plan, input, new Random(1));

        var planned = plan.Attempts.SelectMany(attempt => attempt.Bridges).Distinct().ToList();
        Assert.Equal(planned, chosen.Take(planned.Count));
        Assert.True(chosen.Length > planned.Count);
        Assert.All(chosen.Skip(planned.Count), bridge => Assert.Contains(bridge.Transport, new[] { Transport.Obfs4, Transport.WebTunnel }));
        Assert.Equal(chosen.Length, chosen.DistinctBy(bridge => bridge.Identity).Count());
    }

    /// <summary>The front of a kind stands in the plan already. More lines of it are only more of the same.</summary>
    [Fact]
    public void Kinds_that_are_not_in_the_plan_are_not_tested()
    {
        var input = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Policy = BridgePolicy.OnlyKind, Kind = Transport.Obfs4 });
        var chosen = TestChoice.For(input.Planned(), input, new Random(1));
        Assert.Equal(14, chosen.Length);
        Assert.All(chosen, bridge => Assert.Equal(Transport.Obfs4, bridge.Transport));
    }

    [Fact]
    public void Beside_own_bridges_nothing_else_is_tested_70()
    {
        var own = Sample.Line(Sample.Obfs4(200));
        var input = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Policy = BridgePolicy.Own, Own = [own] });
        Assert.Equal(own, Assert.Single(TestChoice.For(input.Planned(), input, new Random(1))));
    }

    [Fact]
    public void The_others_are_mixed_anew_each_time_44()
    {
        var input = PlanningSamples.Input("IR");
        var plan = input.Planned();
        Assert.Equal(TestChoice.For(plan, input, new Random(1)), TestChoice.For(plan, input, new Random(1)));
        Assert.NotEqual(TestChoice.For(plan, input, new Random(1)), TestChoice.For(plan, input, new Random(2)));
    }

    [Fact]
    public void Bridges_on_ports_that_Tor_may_not_use_are_not_tested()
    {
        var input = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Policy = BridgePolicy.OnlyKind, Kind = Transport.Plain });
        var expert = input.Request.Expert;
        input = input with { Request = input.Request with { Expert = expert with { Tor = expert.Tor with { AllowedPorts = [443] } } } };
        Assert.Empty(TestChoice.For(input.Planned(), input, new Random(1)));

        var allowed = Sample.Line($"203.0.113.250:443 {Sample.Fingerprint}");
        input = input with { Known = [.. input.Known, allowed] };
        Assert.Equal(allowed, Assert.Single(TestChoice.For(input.Planned(), input, new Random(1))));
    }

    [Fact]
    public async Task What_the_test_finds_is_first_in_the_next_plan()
    {
        await using var internet = new TestInternet();
        internet.GoodForProgram.Add("192.0.2.33");
        var input = PlanningSamples.Input("IR", PlanningSamples.Automatic with { Policy = BridgePolicy.OnlyKind, Kind = Transport.Obfs4 });
        var report = await internet.Tester().TestAsync(input.Planned(), input, new Random(1), TestContext.Current.CancellationToken);
        Assert.All(Enumerable.Range(1, 5), seed => Assert.Equal("192.0.2.33", (input with { Test = report.ForPlan() }).Planned(seed).Attempts[0].Bridges[0].Host));
    }
}
