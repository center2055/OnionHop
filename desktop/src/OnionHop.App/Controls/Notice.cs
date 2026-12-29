using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace OnionHop.App.Controls;

/// <summary>One or two sentences that somebody should know before they go on, with a short warm bar in front.</summary>
internal sealed class Notice : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty = TextBlock.TextProperty.AddOwner<Notice>();

    /// <summary>A control that nobody can press is left out for a screen reader, unless it says that it counts.</summary>
    static Notice()
    {
        AutomationProperties.AccessibilityViewProperty.OverrideDefaultValue<Notice>(AccessibilityView.Content);
        AutomationProperties.ControlTypeOverrideProperty.OverrideDefaultValue<Notice>(AutomationControlType.Text);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) AutomationProperties.SetName(this, Text);
    }
}
