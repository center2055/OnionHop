using OnionHop.Core.Bridges;

namespace OnionHop.Core.Planning;

internal enum DeadlineDecision
{
    GoOn,

    /// <summary>The time is over, but Tor got through and still moves.</summary>
    GoOnLonger,

    End,

    /// <summary>It only stands still, and somebody else may be faster. It gets its full time after them.</summary>
    LetOthersFirst,
}

/// <summary>
/// When a try ends. Only how far Tor is counts here: single bridges that fail are no reason, because Tor asks many at once
/// (#44).
/// </summary>
internal static class AttemptDeadline
{
    /// <summary>In Tor's percent: a relay has accepted a connection, and the handshake with it is done.</summary>
    private const int Answered = 10, GotThrough = 15;

    /// <summary>Even a slow network opens one of several connections in this time. If not, something blocks all relays.</summary>
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);

    /// <summary>Measured where only web traffic gets out: obfs4 answers there and then often stands still for good.</summary>
    private static readonly TimeSpan ShortStallLimit = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan LongestTry = TimeSpan.FromMinutes(4);

    /// <summary>For a network in which nobody has answered yet. A try that gets through goes on after that time like any other.</summary>
    public static PlannedAttempt Shortened(PlannedAttempt attempt) =>
        attempt.BudgetIsExact || attempt.Budget <= AnswerLimit ? attempt : attempt with { Budget = AnswerLimit };

    /// <param name="attempt">The try and its planned time.</param>
    /// <param name="elapsed">Since the engine runs.</param>
    /// <param name="percent">How far Tor is.</param>
    /// <param name="sinceProgress">How long it has been there.</param>
    /// <param name="othersWait">Another kind of bridge has answered the test and has not had its turn yet.</param>
    public static DeadlineDecision Decide(PlannedAttempt attempt, TimeSpan elapsed, int percent, TimeSpan sinceProgress, bool othersWait)
    {
        // Only where Tor connects by itself: the bridge programs report their connections later or not at all.
        var connectsItself = attempt.Way.Transport is Transport.Direct or Transport.Plain;
        if (connectsItself && !attempt.BudgetIsExact && percent < Answered && elapsed >= AnswerLimit) return DeadlineDecision.End;
        if (othersWait && !attempt.BudgetIsExact && sinceProgress >= ShortStallLimit) return DeadlineDecision.LetOthersFirst;
        if (elapsed < attempt.Budget) return DeadlineDecision.GoOn;

        var stillMoves = percent >= GotThrough && sinceProgress < StallLimit && elapsed < LongestTry;
        return stillMoves && !attempt.BudgetIsExact ? DeadlineDecision.GoOnLonger : DeadlineDecision.End;
    }
}
