using System.Globalization;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tests.Planning;

namespace OnionHop.Tests.Bridges.Supply;

/// <summary>What a connect gets when there is a saved copy of each age and kind.</summary>
public sealed class KnownBridgesTests
{
    private static readonly DateTimeOffset Now = BundledData.AsOf.AddDays(10);

    private static readonly SavedList Newer = new(BundledData.AsOf.AddDays(5), [.. ListText.Of(Transport.Obfs4, 30).Split('\n')]);

    [Fact]
    public void Without_a_copy_there_are_the_lists_of_the_program()
    {
        var known = new KnownBridges(SavedLists.Empty, Now);
        Assert.Equal(BundledData.Lists.Where(bridge => bridge.Transport == Transport.Obfs4), known.ListOf(Transport.Obfs4));
        Assert.Subset(known.All.ToHashSet(), BundledData.BuiltIn.ToHashSet());
        Assert.Same(BundledData.Advice, known.Advice);
        Assert.Empty(known.FromTor("IR"));
    }

    /// <summary>The copy of an old version stayed in use for months after an update (3.13).</summary>
    [Theory]
    [InlineData(5, true)]
    [InlineData(10, true)]
    [InlineData(0, false)]
    [InlineData(-30, false)]
    [InlineData(11, false)]
    public void Older_list_never_replaces_a_newer_one_3_13(int daysAfterTheProgram, bool counts)
    {
        var at = BundledData.AsOf.AddDays(daysAfterTheProgram);
        var saved = new SavedLists(
            Obfs4: Newer with { At = at },
            BuiltIn: new SavedList(at, [Sample.Meek()]),
            Map: new SavedMap(at, """{"xx": {"settings": [{"bridges": {"type": "obfs4"}}]}}"""),
            FromTor: new SavedAnswer("IR", new SavedList(at, [Sample.WebTunnel()])));
        var known = new KnownBridges(saved, Now);
        Assert.Equal(counts, known.ListOf(Transport.Obfs4).SequenceEqual(Newer.Read()));
        Assert.Equal(counts, known.All.Any(bridge => bridge.Raw == Sample.Meek()));
        Assert.Equal(counts, !known.Advice.For("XX").IsEmpty);
        Assert.Equal(counts, !known.FromTor("IR").IsEmpty);
    }

    /// <summary>In 3.x new Snowflake and meek lines never came to an installation that had a list already.</summary>
    [Fact]
    public void New_built_in_bridges_are_added_and_none_is_taken_away()
    {
        var known = new KnownBridges(new SavedLists(BuiltIn: new SavedList(Newer.At, [Sample.Snowflake(), BundledData.BuiltIn[0].Raw])), Now);
        Assert.Equal([.. BundledData.BuiltIn.Select(bridge => bridge.Raw), Sample.Snowflake()], known.All.Take(BundledData.BuiltIn.Length + 1).Select(bridge => bridge.Raw));
        Assert.Equal(known.All.Length, known.All.DistinctBy(bridge => bridge.Identity).Count());
    }

    /// <summary>None shorter than this was ever saved, so the file is damaged.</summary>
    [Theory]
    [InlineData(0, 60)]
    [InlineData(19, 60)]
    [InlineData(20, 20)]
    public void A_list_with_few_good_lines_left_does_not_count(int good, int expected)
    {
        var known = new KnownBridges(new SavedLists(Obfs4: Newer with { Lines = [.. Newer.Lines.Take(good), "obfs4 damaged", "", null!] }), Now);
        Assert.Equal(expected, known.ListOf(Transport.Obfs4).Length);
    }

    /// <summary>They are the first that a censor blocks, so they do not go in front of others.</summary>
    [Fact]
    public void Of_the_bridges_from_Tor_those_that_everybody_has_are_left_out()
    {
        var everybodys = BundledData.BuiltIn.First(bridge => bridge.Transport == Transport.Obfs4);
        var known = new KnownBridges(new SavedLists(FromTor: new SavedAnswer(null, new SavedList(Newer.At, [everybodys.Raw, Sample.Obfs4()]))), Now);
        Assert.Equal(Sample.Obfs4(), Assert.Single(known.FromTor(null)).Raw);
        Assert.Empty(known.FromTor("IR"));
    }

    [Fact]
    public void Bridges_from_Tor_go_first_in_the_plan_and_do_not_change_the_order_of_the_kinds()
    {
        var input = PlanningSamples.Input("IR");
        var given = input with { FromTor = [Sample.Line(Sample.Obfs4(201)), Sample.Line(Sample.Obfs4(202))] };
        var (plan, before) = (given.Planned(), input.Planned());
        Assert.Equal((before.Risk, before.TestFirst), (plan.Risk, plan.TestFirst));
        Assert.Equal(before.Kinds(), plan.Kinds());
        var obfs4 = plan.Attempts.First(attempt => attempt.Way.Transport == Transport.Obfs4);
        Assert.Equal(BridgeOrigin.TorForCountry, obfs4.Way.Origin);
        Assert.Equal(given.FromTor, obfs4.Bridges.Take(2));
        Assert.True(obfs4.Bridges.Length > 2);

        // The bridges in the advice for the country are the same for everybody there, so they come behind.
        var advised = given with { Advice = CircumventionMap.Parse("""{"ir": {"settings": [{"bridges": {"type": "obfs4", "bridge_strings": ["LINE"]}}]}}""".Replace("LINE", Sample.Obfs4(203), StringComparison.Ordinal), Now)! };
        Assert.Equal([201, 202, 203], advised.Planned().Attempts[0].Bridges.Take(3).Select(bridge => int.Parse(bridge.Host.Split('.')[^1], CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Beside_own_bridges_there_are_none_from_Tor_70()
    {
        var own = PlanningSamples.Automatic with { Policy = BridgePolicy.Own, Own = [Sample.Line(Sample.Obfs4(1))] };
        var plan = (PlanningSamples.Input("IR", own) with { FromTor = [Sample.Line(Sample.Obfs4(201))] }).Planned();
        Assert.Equal(own.Own, plan.Attempts.SelectMany(attempt => attempt.Bridges));
    }
}
