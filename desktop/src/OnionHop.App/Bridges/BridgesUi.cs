using System.Collections.Immutable;
using OnionHop.App.Home;

namespace OnionHop.App.Bridges;

/// <summary>What the page shows beside the lines of the list.</summary>
/// <param name="Way">The choice that Home uses.</param>
/// <param name="IsScanning">The button stops it then.</param>
/// <param name="ScanLine">How far the scan is, or what it has found.</param>
/// <param name="Title">Above the list.</param>
/// <param name="IsPublic">The list has public bridges and not those of the user.</param>
/// <param name="Reconnects">The connection uses this list, so a change of it is felt.</param>
/// <param name="Empty">Stands there instead of lines.</param>
/// <param name="Foot">Below the list.</param>
/// <param name="Fronts">How many front addresses the user has added.</param>
internal sealed record BridgesUi(HomePick Way, bool IsScanning, string ScanLine, string Title, bool IsPublic, bool Reconnects, string Empty, Foot Foot, string Fronts);

/// <summary>What can be done now.</summary>
/// <param name="Text">What it is about.</param>
/// <param name="Buttons">The best one first.</param>
/// <param name="IsAddress">The text is the address of a bridge.</param>
internal sealed record Foot(string Text, ImmutableArray<BridgesButton> Buttons, bool IsAddress = false)
{
    public static Foot Nothing { get; } = new("", []);

    public bool IsThere => Text.Length > 0 || Buttons.Length > 0;
}

/// <param name="Action">What it does.</param>
/// <param name="Text">What stands on it.</param>
/// <param name="IsNext">The one that helps most.</param>
internal sealed record BridgesButton(BridgesAction Action, string Text, bool IsNext = false);

internal enum BridgesAction
{
    Test,
    Copy,
    UseOnlyChosen,
    UseAll,
    SwitchOn,
    SwitchOff,
    Change,
    Delete,
    AddChosen,
    Undo,
    UseOnlyAnswering,
    AddAnswering,
    AskTor,
    LoadLists,
    AddFromTor,
    SetClock,
    CloseSheet,
}
