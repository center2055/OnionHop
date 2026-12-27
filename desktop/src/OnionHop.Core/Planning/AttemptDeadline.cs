using OnionHop.Core.Bridges;

namespace OnionHop.Core.Planning;

internal enum DeadlineDecision
{
    GoOn,

    /// <summary>The time is over, but Tor got through and still moves.</summary>
    GoOnLonger,

    End,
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
    private static readonly TimeSpan LongestTry = TimeSpan.FromMinutes(4);

    /// <summary>For a network in which nobody has answered yet. A try that gets through goes on after that time like any other.</summary>
    public static PlannedAttempt Shortened(PlannedAttempt attempt) =>
        attempt.BudgetIsExact || attempt.Budget <= AnswerLimit ? attempt : attempt with { Budget = AnswerLimit };

    public static DeadlineDecision Decide(PlannedAttempt attempt, TimeSpan elapsed, int percent, TimeSpan sinceProgress)
    {
        // Only where Tor connects by itself: the bridge programs report their connections later or not at all.
        var connectsItself = attempt.Way.Transport is Transport.Direct or Transport.Plain;
        if (connectsItself && !attempt.BudgetIsExact && percent < Answered && elapsed >= AnswerLimit) return DeadlineDecision.End;
        if (elapsed < attempt.Budget) return DeadlineDecision.GoOn;

        var stillMoves = percent >= GotThrough && sinceProgress < StallLimit && elapsed < LongestTry;
        return stillMoves && !attempt.BudgetIsExact ? DeadlineDecision.GoOnLonger : DeadlineDecision.End;
    }
}
