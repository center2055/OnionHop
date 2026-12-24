namespace OnionHop.Core.Bridges;

/// <summary>
/// Tor contacts all bridges of a try at once, and each contact shows this computer and the bridge to the provider.
/// So there are few, and still enough for lists in which many are dead.
/// </summary>
public static class BridgeLimits
{
    public const int PerAttempt = 12;
    public const int PerProbe = 24;

    /// <summary>Once so many have answered, the others are not asked any more.</summary>
    public const int EnoughAnswers = 10;
}
