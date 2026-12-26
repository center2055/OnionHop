namespace OnionHop.Core.Bridges.Testing;

/// <summary>How much a test may do. What was found before a limit always counts.</summary>
/// <param name="MostContacts">Servers of all kinds together, because the provider can see each of them.</param>
/// <param name="EnoughAnswers">After so many right answers nobody else is asked.</param>
/// <param name="Time">For the whole test.</param>
public sealed record TestLimits(int MostContacts, int EnoughAnswers, TimeSpan Time)
{
    /// <summary>The user waits for the connection meanwhile. This time is not taken from the tries (3.9).</summary>
    public static TestLimits BeforeConnect { get; } = new(BridgeLimits.PerProbe, BridgeLimits.EnoughAnswers, TimeSpan.FromSeconds(12));

    /// <summary>For own bridges, where the user wants to know about each of them (#98). They can stop it at any time.</summary>
    public static TestLimits EveryOne { get; } = new(int.MaxValue, int.MaxValue, TimeSpan.FromMinutes(10));
}
