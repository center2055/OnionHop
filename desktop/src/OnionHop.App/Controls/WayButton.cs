using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Automation.Peers;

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

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>That of Avalonia marks the button when a screen reader chooses it, and nobody hears of it.</summary>
    private sealed class Peer(WayButton button) : RadioButtonAutomationPeer(button), ISelectionItemProvider
    {
        void ISelectionItemProvider.Select()
        {
            EnsureEnabled();
            button.OnClick();
        }
    }
}
