using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace OnionHop.App.Controls;

/// <summary>One line of a list to choose from.</summary>
/// <param name="Value">What is saved. Two lines never have the same one.</param>
/// <param name="Text">The line itself.</param>
/// <param name="Hint">Smaller, below the text.</param>
/// <param name="Aside">At the end of the line, for example a number.</param>
internal record Choice(object? Value, string Text, string? Hint = null, string? Aside = null)
{
    /// <summary>Lists without a template and screen readers take this.</summary>
    public override string ToString() => Text;
}

/// <summary>
/// Keeps the saved value of a list apart from the line that it marks. A list that is filled again has nothing marked for
/// a moment, and in 3.x that moment overwrote what the user had chosen (#57).
/// </summary>
internal sealed class ChosenValue
{
    private readonly SelectingItemsControl _list;
    private readonly StyledProperty<object?> _property;
    private bool _isShowing;

    public ChosenValue(SelectingItemsControl list, StyledProperty<object?> property)
    {
        (_list, _property) = (list, property);
        list.SelectionChanged += (_, _) => Take();
        list.PropertyChanged += (_, change) =>
        {
            if (change.Property == property || change.Property == ItemsControl.ItemsSourceProperty) Show();
        };
    }

    private void Take()
    {
        if (!_isShowing && _list.SelectedItem is Choice choice) _list.SetCurrentValue(_property, choice.Value);
    }

    private void Show()
    {
        _isShowing = true;
        _list.SelectedItem = _list.Items.OfType<Choice>().FirstOrDefault(choice => Equals(choice.Value, _list.GetValue(_property)));
        _isShowing = false;
    }
}
