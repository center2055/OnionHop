using System.Net;

namespace OnionHop.Core.Connecting;

/// <summary>Where the connection stands. The same names as in the Android app.</summary>
public abstract record ConnectionState
{
    private ConnectionState() { }

    public sealed record Off : ConnectionState;

    /// <summary>
    /// The question of the system for admin rights is open, and nothing begins before the answer. A connection that stands goes
    /// on beside such a question and is shown as before.
    /// </summary>
#pragma warning disable CA1711 // The rule keeps this ending for old .NET security classes.
    public sealed record NeedsPermission : ConnectionState;
#pragma warning restore CA1711

    public sealed record Preparing(PrepareStep Step) : ConnectionState;

    /// <summary>One of the planned tries is running.</summary>
    public sealed record Connecting(Attempt Now, int Planned) : ConnectionState;

    /// <summary>Tor is ready; whether real data comes through is being tried.</summary>
    public sealed record Checking(Attempt Now) : ConnectionState;

    /// <summary>The exit is null until its address is known.</summary>
    public sealed record Connected(DateTimeOffset Since, Way Way, ExitInfo? Exit) : ConnectionState;

    /// <summary>Was connected and lost Tor. Proxy and tunnel stay on, so nothing leaves past Tor. Without a try there is a pause until the next.</summary>
    public sealed record Reconnecting(Reason Cause, Attempt? Now, DateTimeOffset? NextTry) : ConnectionState;

    public sealed record NoInternet(DateTimeOffset Since) : ConnectionState;

    public sealed record Failed(FailureReport Report) : ConnectionState;

    /// <summary>Everything is being put back, on a wish of the user or before <see cref="Failed"/>.</summary>
    public sealed record Disconnecting : ConnectionState;
}

public enum PrepareStep
{
    Files,
    Network,
    Bridges,
}

/// <summary>What websites see. The country is only an estimate.</summary>
public sealed record ExitInfo(IPAddress Address, string? Country);
