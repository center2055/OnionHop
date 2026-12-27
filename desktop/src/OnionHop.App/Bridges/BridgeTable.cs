using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace OnionHop.App.Bridges;

/// <summary>
/// The lines of the list. It says whether somebody has scrolled away from its beginning, and a second click on the only
/// chosen line lets it go again.
/// </summary>
internal sealed class BridgeTable : ListBox
{
    public static readonly StyledProperty<bool> IsScrolledProperty = AvaloniaProperty.Register<BridgeTable, bool>(nameof(IsScrolled), defaultBindingMode: BindingMode.OneWayToSource);

    public bool IsScrolled
    {
        get => GetValue(IsScrolledProperty);
        set => SetValue(IsScrolledProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(BridgeTable);

    public override bool UpdateSelectionFromEvent(Control container, RoutedEventArgs eventArgs)
    {
        var isOnlyOne = Selection.Count == 1 && container is ListBoxItem { IsSelected: true };
        if (isOnlyOne && eventArgs is PointerEventArgs { KeyModifiers: KeyModifiers.None } pointer && !pointer.Properties.IsRightButtonPressed && ShouldTriggerSelection(container, pointer))
        {
            Selection.Clear();
            eventArgs.Handled = true;
            return true;
        }

        return base.UpdateSelectionFromEvent(container, eventArgs);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (e.NameScope.Find<ScrollViewer>("PART_ScrollViewer") is { } scroller)
        {
            scroller.ScrollChanged += (_, _) => SetCurrentValue(IsScrolledProperty, scroller.Offset.Y > 0);
        }
    }
}
