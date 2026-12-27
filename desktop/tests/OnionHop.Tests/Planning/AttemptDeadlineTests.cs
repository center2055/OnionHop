using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;

namespace OnionHop.Tests.Planning;

public sealed class AttemptDeadlineTests
{
    [Theory] // 45 seconds are planned.
    [InlineData(44, 0, 44, nameof(DeadlineDecision.GoOn))]
    [InlineData(45, 0, 45, nameof(DeadlineDecision.End))]
    [InlineData(45, 10, 1, nameof(DeadlineDecision.End))]
    [InlineData(45, 14, 1, nameof(DeadlineDecision.End))]
    [InlineData(45, 15, 1, nameof(DeadlineDecision.GoOnLonger))]
    [InlineData(50, 50, 20, nameof(DeadlineDecision.GoOnLonger))]
    [InlineData(90, 50, 59, nameof(DeadlineDecision.GoOnLonger))]
    [InlineData(90, 50, 60, nameof(DeadlineDecision.End))]
    [InlineData(180, 80, 59, nameof(DeadlineDecision.GoOnLonger))]
    [InlineData(239, 95, 1, nameof(DeadlineDecision.GoOnLonger))]
    [InlineData(240, 95, 1, nameof(DeadlineDecision.End))]
    public void Goes_on_past_the_limit_only_while_Tor_moves(int elapsed, int percent, int sinceProgress, string wanted) => // (3.9)
        Assert.Equal(wanted, Decide(Transport.Obfs4, 45, false, elapsed, percent, sinceProgress).ToString());

    [Theory]
    [InlineData(29, 5, 29, nameof(DeadlineDecision.GoOn))]
    [InlineData(60, 80, 59, nameof(DeadlineDecision.End))]
    [InlineData(59, 0, 59, nameof(DeadlineDecision.GoOn))]
    [InlineData(60, 99, 0, nameof(DeadlineDecision.End))]
    public void A_limit_of_the_user_is_exact(int elapsed, int percent, int sinceProgress, string wanted) => // (3.9)
        Assert.Equal(wanted, Decide(Transport.Direct, 60, true, elapsed, percent, sinceProgress).ToString());

    [Theory]
    [InlineData(Transport.Direct, nameof(DeadlineDecision.End))]
    [InlineData(Transport.Plain, nameof(DeadlineDecision.End))]
    [InlineData(Transport.Obfs4, nameof(DeadlineDecision.GoOn))]
    [InlineData(Transport.Snowflake, nameof(DeadlineDecision.GoOn))]
    public void A_blocked_network_shows_early_where_Tor_connects_by_itself(Transport kind, string wanted)
    {
        Assert.Equal(DeadlineDecision.GoOn, Decide(kind, 90, false, 29, 5, 29));
        Assert.Equal(wanted, Decide(kind, 90, false, 30, 9, 5).ToString());
        Assert.Equal(DeadlineDecision.GoOn, Decide(kind, 90, false, 30, 10, 20));
    }

    /// <summary>Another kind has answered and waits. Whoever moves keeps its time, and so does a limit of the user.</summary>
    [Theory]
    [InlineData(Transport.Obfs4, false, 100, 72, 29, nameof(DeadlineDecision.GoOnLonger))]
    [InlineData(Transport.Obfs4, false, 100, 72, 30, nameof(DeadlineDecision.LetOthersFirst))]
    [InlineData(Transport.Snowflake, false, 30, 0, 30, nameof(DeadlineDecision.LetOthersFirst))]
    [InlineData(Transport.Direct, false, 60, 50, 30, nameof(DeadlineDecision.LetOthersFirst))]
    [InlineData(Transport.Direct, false, 30, 5, 30, nameof(DeadlineDecision.End))]
    [InlineData(Transport.Obfs4, true, 44, 5, 44, nameof(DeadlineDecision.GoOn))]
    [InlineData(Transport.Obfs4, true, 45, 5, 45, nameof(DeadlineDecision.End))]
    public void A_standstill_ends_early_while_somebody_else_waits(Transport kind, bool isExact, int elapsed, int percent, int sinceProgress, string wanted) =>
        Assert.Equal(wanted, Decide(kind, 45, isExact, elapsed, percent, sinceProgress, othersWait: true).ToString());

    /// <summary>Tor reports each bridge that does not answer. It is no input here, and 60 dead ones look like this.</summary>
    [Fact]
    public void Many_failed_bridges_do_not_end_a_try_that_moves() => // (#44)
        Assert.Equal(DeadlineDecision.GoOnLonger, Decide(Transport.Obfs4, 45, false, 100, 55, 3));

    /// <summary>The page may show a longer planned time than the longest one that is ever added.</summary>
    [Fact]
    public void A_long_plan_is_never_cut() => Assert.Equal(DeadlineDecision.GoOn, Decide(Transport.Snowflake, 600, true, 500, 0, 500));

    private static DeadlineDecision Decide(Transport kind, int budget, bool isExact, int elapsed, int percent, int sinceProgress, bool othersWait = false) => AttemptDeadline.Decide(
        new PlannedAttempt(new Way(kind, BridgeOrigin.Known), AttemptOrigin.General, TimeSpan.FromSeconds(budget), isExact, []),
        TimeSpan.FromSeconds(elapsed), percent, TimeSpan.FromSeconds(sinceProgress), othersWait);
}
