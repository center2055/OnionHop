using Avalonia.Controls;

namespace OnionHop.App.Controls;

/// <summary>
/// One of the ways in a line: through Tor, past it, or nowhere. It never marks itself. What is marked comes from the settings,
/// so it always shows what counts and not what was clicked.
/// </summary>
internal sealed class WayButton : RadioButton
{
    protected override Type StyleKeyOverride => typeof(WayButton);

    protected override void Toggle()
    {
    }
}
