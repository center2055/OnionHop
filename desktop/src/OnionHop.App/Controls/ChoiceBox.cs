using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace OnionHop.App.Controls;

/// <summary>A field that shows the chosen line and opens the list of <see cref="Choice"/>.</summary>
internal sealed class ChoiceBox : ComboBox
{
    public static readonly StyledProperty<object?> ValueProperty =
        AvaloniaProperty.Register<ChoiceBox, object?>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    public ChoiceBox() => _ = new ChosenValue(this, ValueProperty);

    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(ChoiceBox);

    /// <summary>The wheel scrolls the page. Otherwise a setting changes while somebody only reads past it.</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (IsDropDownOpen) base.OnPointerWheelChanged(e);
    }
}
