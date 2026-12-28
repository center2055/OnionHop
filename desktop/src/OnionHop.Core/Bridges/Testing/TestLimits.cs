namespace OnionHop.Core.Bridges.Testing;

/// <summary>How much a test may do. What was found before a limit always counts.</summary>
/// <param name="MostContacts">Servers of all kinds together, because the provider can see each of them.</param>
/// <param name="EnoughAnswers">After so many right answers nobody else is asked.</param>
/// <param name="Time">For the whole test.</param>
/// <param name="TimeForOne">For one server.</param>
public sealed record TestLimits(int MostContacts, int EnoughAnswers, TimeSpan Time, TimeSpan TimeForOne)
{
    /// <summary>
    /// The user waits for the connection meanwhile. This time is not taken from the tries (3.9). A bridge that needs longer
    /// than this for a few small messages is not the one to begin with.
    /// </summary>
    public static TestLimits BeforeConnect { get; } = new(BridgeLimits.PerProbe, BridgeLimits.EnoughAnswers, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(5));

    /// <summary>For a test that the user has started and wants to know about each bridge (#98). They can stop it at any time.</summary>
    public static TestLimits EveryOne { get; } = new(int.MaxValue, int.MaxValue, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(10));

    /// <summary>For a search among public bridges. The provider sees everybody who is asked, so it ends when there are enough for a try.</summary>
    public static TestLimits Search { get; } = EveryOne with { EnoughAnswers = BridgeLimits.EnoughAnswers };
}
