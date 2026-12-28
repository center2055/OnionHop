using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Bridges.Testing;

/// <summary>What the planner gets to hear of a test.</summary>
public sealed class BridgeTestReportTests
{
    [Fact]
    public void The_fastest_bridge_comes_first()
    {
        var plan = Report(Works(1, 300), Works(2, 100), Silent(3), Works(4, 200)).ForPlan();
        Assert.Equal(["192.0.2.2", "192.0.2.4", "192.0.2.1"], plan.Answered.Select(bridge => bridge.Host));
    }

    /// <summary>One obfs4 bridge has answered, so silence can be believed. The kind with five silent ones is the one that is blocked.</summary>
    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(4, 3, false)]
    [InlineData(4, 0, true)]
    [InlineData(5, 40, true)]
    [InlineData(0, 5, false)]
    public void A_kind_is_silent_only_when_many_were_asked_or_all_there_are(int asked, int notAsked, bool isSilent)
    {
        TestedBridge[] plain = [.. Enumerable.Range(1, asked + notAsked).Select(number => new TestedBridge(Sample.Line(Sample.Plain(number)), number <= asked ? TestAnswer.Silent : TestAnswer.NotAsked))];
        Assert.Equal(isSilent, Report([Works(1, 100), .. plain]).ForPlan().Silent.Contains(Transport.Plain));
    }

    [Fact]
    public void A_kind_of_which_one_answered_is_not_silent() =>
        Assert.Empty(Report([Works(1, 100), .. Enumerable.Range(2, 4).Select(Silent)]).ForPlan().Silent);

    /// <summary>Probably the network blocks the test and not the bridges.</summary>
    [Theory]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void Silence_is_not_believed_when_fewer_than_one_in_five_answer_74(int silent, bool isBelieved)
    {
        var plain = Enumerable.Range(1, 6).Select(number => new TestedBridge(Sample.Line(Sample.Plain(number)), TestAnswer.Silent));
        var result = new BridgeTestReport([Works(1, 100), .. Enumerable.Range(2, silent).Select(Silent), .. plain], ["dead.example"], null).ForPlan();
        Assert.Equal(isBelieved, result.Silent.Contains(Transport.Plain));
        Assert.Equal(isBelieved, result.DeadFronts.Contains("dead.example"));

        // What did answer counts in any case.
        Assert.Single(result.Answered);
    }

    [Fact]
    public void A_test_without_any_answer_changes_nothing_74()
    {
        var result = new BridgeTestReport([.. Enumerable.Range(1, 9).Select(Silent)], ["dead.example"], null).ForPlan();
        Assert.Empty(result.Answered);
        Assert.Empty(result.Silent);
        Assert.Empty(result.DeadFronts);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void The_page_warns_when_fewer_than_one_in_five_answer_74(int silent, bool isDoubtful) =>
        Assert.Equal(isDoubtful, Report([Works(1, 100), .. Enumerable.Range(2, silent).Select(Silent)]).IsDoubtful);

    /// <summary>If somebody was asked and nobody has answered, a connect looks whether there is any internet.</summary>
    [Fact]
    public void The_plan_hears_how_many_were_asked()
    {
        Assert.Equal(9, Report([.. Enumerable.Range(1, 9).Select(Silent)]).ForPlan().Asked);
        Assert.Equal(2, Report(Works(1, 100), Silent(2)).ForPlan().Asked);
        Assert.Equal(0, Report(new TestedBridge(Sample.Line(Sample.Obfs4(1)), TestAnswer.NotAsked)).ForPlan().Asked);
    }

    /// <summary>With three own bridges the page can say that none answers, and all three stay.</summary>
    [Fact]
    public void Short_lists_have_a_result_for_every_line_98()
    {
        var report = Report(Silent(1), Silent(2), Silent(3));
        Assert.Equal(3, report.Asked);
        Assert.Empty(report.Answered);
        Assert.Equal(3, report.Bridges.Length);
        Assert.Empty(report.ForPlan().Silent);
    }

    /// <summary>Else a wrong clock or a bridge program that does not start would mark all bridges of the user as dead.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(ReasonCode.ClockWrong, true)]
    [InlineData(ReasonCode.TransportBlockedLocally, true)]
    public void Silence_is_kept_only_if_nothing_is_wrong_here(ReasonCode? problem, bool isOldResultLeft)
    {
        var (before, now) = (new LastTest(DateTimeOffset.UnixEpoch, true, 7), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var own = OwnBridges.Empty.Add(Enumerable.Range(1, 4).Select(number => new OwnBridge(Sample.Obfs4(number), Test: before)));
        var report = new BridgeTestReport([Works(1, 80), Silent(2), new TestedBridge(Sample.Line(Sample.Obfs4(3)), TestAnswer.NotAsked)], [], problem is { } code ? new Reason(code) : null);
        Assert.Equal([new LastTest(now, true, 80), isOldResultLeft ? before : new LastTest(now, false), before, before], own.WithTests(report.ToKeep(now)).All.Select(bridge => bridge.Test));
    }

    [Theory]
    [InlineData(false, ReasonCode.NothingGetsOut)]
    [InlineData(true, null)]
    public void Without_a_way_out_silence_says_nothing_about_a_bridge(bool hasAnswer, ReasonCode? problem)
    {
        var report = new BridgeTestReport([hasAnswer ? Works(1, 80) : Silent(1), Silent(2)], ["dead.example"], null).WithoutInternet();
        Assert.Equal([hasAnswer ? TestAnswer.Works : TestAnswer.NotAsked, TestAnswer.NotAsked], report.Bridges.Select(tested => tested.Answer));
        Assert.Empty(report.DeadFronts);
        Assert.Equal(problem, report.Problem?.Code);
    }

    private static BridgeTestReport Report(params TestedBridge[] bridges) => new([.. bridges], [], null);

    private static TestedBridge Works(int number, int milliseconds) => new(Sample.Line(Sample.Obfs4(number)), TestAnswer.Works, milliseconds);

    private static TestedBridge Silent(int number) => new(Sample.Line(Sample.Obfs4(number)), TestAnswer.Silent);
}
