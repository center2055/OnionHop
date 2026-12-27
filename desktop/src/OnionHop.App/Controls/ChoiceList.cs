using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace OnionHop.App.Controls;

/// <summary>
/// A list of <see cref="Choice"/> of which one is chosen. The arrow keys only move through it, Enter and Space choose.
/// Otherwise every step through the list would already change something.
/// </summary>
internal class ChoiceList : ListBox
{
    public static readonly StyledProperty<object?> ValueProperty =
        AvaloniaProperty.Register<ChoiceList, object?>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Also runs when the user takes the line that was already chosen, for example to close the list.</summary>
    public static readonly StyledProperty<ICommand?> TakenCommandProperty = AvaloniaProperty.Register<ChoiceList, ICommand?>(nameof(TakenCommand));

    public ChoiceList() => _ = new ChosenValue(this, ValueProperty);

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public ICommand? TakenCommand
    {
        get => GetValue(TakenCommandProperty);
        set => SetValue(TakenCommandProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ChoiceList);

    public override bool UpdateSelectionFromEvent(Control container, RoutedEventArgs eventArgs)
    {
        if (!base.UpdateSelectionFromEvent(container, eventArgs)) return false;
        TakenCommand?.Execute(null);
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var forward = FlowDirection == FlowDirection.LeftToRight ? Key.Right : Key.Left;
        var back = FlowDirection == FlowDirection.LeftToRight ? Key.Left : Key.Right;
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Down || e.Key == forward) e.Handled = MoveFocus(1);
        else if (e.Key == Key.Up || e.Key == back) e.Handled = MoveFocus(-1);
        else base.OnKeyDown(e);
    }

    private bool MoveFocus(int step)
    {
        var from = Enumerable.Range(0, ItemCount).FirstOrDefault(index => ContainerFromIndex(index)?.IsKeyboardFocusWithin == true, -1);
        for (var i = 1; i <= ItemCount; i++)
        {
            var next = (from + (i * step) + (ItemCount * 2)) % ItemCount;
            ScrollIntoView(next);
            if (ContainerFromIndex(next) is { IsEffectivelyEnabled: true } container) return container.Focus(NavigationMethod.Directional);
        }

        return false;
    }
}

/// <summary>Two to four choices beside each other.</summary>
internal sealed class Segments : ChoiceList
{
    protected override Type StyleKeyOverride => typeof(Segments);
}

/// <summary>Short words that need no line of their own.</summary>
internal sealed class Chips : ChoiceList
{
    protected override Type StyleKeyOverride => typeof(Chips);
}

/// <summary>The parts of a page. While a search goes through all of them, none is marked.</summary>
internal sealed class Tabs : ChoiceList
{
    protected override Type StyleKeyOverride => typeof(Tabs);
}
