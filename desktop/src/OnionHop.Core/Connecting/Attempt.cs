namespace OnionHop.Core.Connecting;

/// <summary>One try to get into the Tor network. The running one changes with every report of the engine.</summary>
public sealed record Attempt(
    int Number,
    Way Way,
    AttemptOrigin Origin,
    DateTimeOffset StartedAt,
    TimeSpan Elapsed,
    // The furthest the engine came, in percent and as a stage.
    int Percent,
    BootstrapStage Reached,
    int BridgesOffered,
    // How many of them answered the test before. Null: they were not tested.
    int? BridgesAnswered,
    AttemptResult Result,
    Reason? Reason);

/// <summary>Why this way is tried, for the list on Home.</summary>
public enum AttemptOrigin
{
    WorkedHereBefore,
    Chosen,
    ForThisCountry,
    General,
    LastResort,
}

public enum AttemptResult
{
    Running,

    /// <summary>Real data came through, not only 100 percent (#98).</summary>
    Works,

    Failed,
    Canceled,
}
