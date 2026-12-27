using System.Collections.Immutable;
using Avalonia.Automation.Peers;

namespace OnionHop.App.Controls;

/// <summary>The way through Tor.</summary>
/// <param name="Boxes">Three relays, or a single box for an engine that does not tell them.</param>
/// <param name="IsCertain">The traffic goes this way now.</param>
internal sealed record RelayRoute(ImmutableArray<RelayBox> Boxes, bool IsCertain = false);

/// <summary>One relay, as its box shows it.</summary>
/// <param name="Place">1 is the first relay or the bridge, 2 the middle one, 3 the exit.</param>
/// <param name="Label">What stands at this place.</param>
/// <param name="Value">The country, the kind of bridge or what else is known.</param>
/// <param name="Tip">What it means.</param>
/// <param name="CanChoose">A press opens a choice.</param>
/// <param name="IsPlan">What the user wants, not what is.</param>
internal sealed record RelayBox(int Place, string Label, string Value, string? Tip = null, bool CanChoose = false, bool IsPlan = false)
{
    /// <summary>Tor is on its way to this one.</summary>
    public bool IsNext { get; init; }

    /// <summary>It went wrong here.</summary>
    public bool IsWarm { get; init; }

    public bool HasOneBefore => Place > 1;

    public string Name => $"{Label}: {Value}";

    public AutomationControlType Kind => CanChoose ? AutomationControlType.Button : AutomationControlType.Text;
}
