using System.Collections.Immutable;
using OnionHop.Core.Log;

namespace OnionHop.Core.Connecting;

/// <summary>
/// Why something did not work. The detail is English and only for the log and the report. People read a sentence that belongs
/// to the code.
/// </summary>
public sealed record Reason(ReasonCode Code, string? Detail = null)
{
    private static readonly Redactor Redactor = new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Often the words of Tor, of a program or of the system, with a bridge or an address in them. Cleaned here, so that no
    /// place that shows it has to think of that.
    /// </summary>
    public string? Detail { get; } = Detail is null ? null : Redactor.Clean(Detail);

    public override string ToString() => Detail is null ? $"{Code}" : $"{Code} ({Detail})";
}

/// <summary>Carries a reason out of a step that has a result to return when it goes well.</summary>
public sealed class ReasonException(Reason reason) : Exception(reason.ToString())
{
    public Reason Reason { get; } = reason;
}

/// <summary>What Home shows when it did not work.</summary>
public sealed record FailureReport(Reason Main, RouteStop BrokeAt, ImmutableArray<NextStep> NextSteps)
{
    public static FailureReport Of(Reason main)
    {
        var row = ReasonTable.Of(main.Code);
        return new FailureReport(main, row.BreaksAt ?? throw new ArgumentException($"{main.Code} is not a failure."), row.NextSteps);
    }
}

/// <summary>The places on the way to a website. Home has a box for each of the relays.</summary>
public enum RouteStop
{
    ThisComputer,
    FirstHop,
    Middle,
    Exit,
    Internet,
}
