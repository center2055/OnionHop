using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace OnionHop.App.Controls;

/// <summary>
/// A long list whose lines have columns. It says whether somebody has scrolled away from its beginning, and a second click on
/// the only chosen line lets it go again. The arrow keys up and down go from line to line, those to the sides through the
/// buttons in a line.
/// </summary>
internal sealed class Table : ListBox
{
    public static readonly StyledProperty<bool> IsScrolledProperty = AvaloniaProperty.Register<Table, bool>(nameof(IsScrolled), defaultBindingMode: BindingMode.OneWayToSource);

    public bool IsScrolled
    {
        get => GetValue(IsScrolledProperty);
        set => SetValue(IsScrolledProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Table);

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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Left or Key.Right) e.Handled = MoveInLine(e.Source as Visual, (e.Key == Key.Right) == (FlowDirection == FlowDirection.LeftToRight) ? 1 : -1);
        if (!e.Handled) base.OnKeyDown(e);
    }

    /// <summary>Before the first button comes the line itself.</summary>
    private static bool MoveInLine(Visual? from, int step)
    {
        if (from?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } line) return false;
        List<InputElement> stops = [line, .. line.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible)];
        var next = stops.IndexOf((InputElement)from) + step;
        return next >= 0 && next < stops.Count && stops[next].Focus(NavigationMethod.Directional);
    }
}
