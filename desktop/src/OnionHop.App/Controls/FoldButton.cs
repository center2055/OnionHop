using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace OnionHop.App.Controls;

/// <summary>Opens and closes what lies below it. It always looks the same, so a screen reader has to say which of the two it is now.</summary>
internal sealed class FoldButton : Button
{
    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<FoldButton, bool>(nameof(IsOpen));

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsOpenProperty) return;
        var (before, now) = change.GetOldAndNewValue<bool>();
        ControlAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateOf(before), StateOf(now));
    }

    private static ExpandCollapseState StateOf(bool isOpen) => isOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    private sealed class Peer(FoldButton button) : ButtonAutomationPeer(button), IExpandCollapseProvider
    {
        public ExpandCollapseState ExpandCollapseState => StateOf(button.IsOpen);

        public bool ShowsMenu => false;

        public void Expand()
        {
            if (!button.IsOpen) Invoke();
        }

        public void Collapse()
        {
            if (button.IsOpen) Invoke();
        }
    }
}
