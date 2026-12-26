using System.Collections.Immutable;
using Avalonia.Automation.Peers;

namespace OnionHop.App.Controls;

internal enum RouteTone
{
    Working,
    Protected,
    Trouble,
}

/// <summary>What the line of the route shows.</summary>
/// <param name="Reached">0 is this computer, 1 to 3 are the relays, 4 is the internet. Between them it is under way.</param>
/// <param name="Tone">The colour of the part that is reached.</param>
/// <param name="BrokenAt">The stop that did not work.</param>
/// <param name="IsShut">Nothing gets to the internet, not even past Tor.</param>
/// <param name="HasDirectLine">Something goes to the internet past Tor.</param>
/// <param name="HidesRelays">The engine does not tell the relays, so they are one stop.</param>
internal sealed record RouteDrawing(
    double Reached, RouteTone Tone = RouteTone.Working, int? BrokenAt = null, bool IsShut = false, bool HasDirectLine = false, bool HidesRelays = false)
{
    public const double Everything = 4;
}

/// <summary>The words under one stop.</summary>
/// <param name="Place">0 to 4.</param>
/// <param name="Label">What stands at this place of the route.</param>
/// <param name="Value">The country, the kind of bridge or what else is known.</param>
/// <param name="Tip">What the stop means.</param>
/// <param name="CanChoose">A press opens a choice.</param>
/// <param name="IsPlan">What the user wants, not what is.</param>
/// <param name="IsWarm">Something is wrong here.</param>
internal sealed record RouteStop(int Place, string Label, string Value, string? Tip = null, bool CanChoose = false, bool IsPlan = false, bool IsWarm = false)
{
    public int Width { get; init; } = 1;

    public bool IsInternet => Place == 4;

    public string Name => $"{Label}: {Value}";

    public AutomationControlType Kind => CanChoose ? AutomationControlType.Button : AutomationControlType.Text;
}

/// <summary>The whole route, so that the line and its words always change together.</summary>
/// <param name="Drawing">The line.</param>
/// <param name="Stops">The words below it.</param>
/// <param name="Note">Beside the thin line: who goes past Tor.</param>
internal sealed record RouteView(RouteDrawing Drawing, ImmutableArray<RouteStop> Stops, string Note = "");
