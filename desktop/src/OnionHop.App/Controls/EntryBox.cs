using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace OnionHop.App.Controls;

/// <summary>
/// A field for a whole number, for example a port. Always read from left to right and without buttons for one more or one
/// less: in 3.x they covered the number (#79). It counts with Enter or when the field is left, never while somebody types.
/// </summary>
internal sealed class NumberBox : TextBox
{
    /// <summary>Null: the field is empty, and the placeholder says what that means.</summary>
    public static readonly StyledProperty<int?> NumberProperty =
        AvaloniaProperty.Register<NumberBox, int?>(nameof(Number), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<int> SmallestProperty = AvaloniaProperty.Register<NumberBox, int>(nameof(Smallest));
    public static readonly StyledProperty<int> LargestProperty = AvaloniaProperty.Register<NumberBox, int>(nameof(Largest), int.MaxValue);
    public static readonly StyledProperty<bool> MayBeEmptyProperty = AvaloniaProperty.Register<NumberBox, bool>(nameof(MayBeEmpty));

    public int? Number
    {
        get => GetValue(NumberProperty);
        set => SetValue(NumberProperty, value);
    }

    public int Smallest
    {
        get => GetValue(SmallestProperty);
        set => SetValue(SmallestProperty, value);
    }

    public int Largest
    {
        get => GetValue(LargestProperty);
        set => SetValue(LargestProperty, value);
    }

    public bool MayBeEmpty
    {
        get => GetValue(MayBeEmptyProperty);
        set => SetValue(MayBeEmptyProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(NumberBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NumberProperty) Show();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Enter) Take();
        else Show();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Take();
    }

    private void Take()
    {
        var text = Text?.Trim() ?? "";
        if (text.Length == 0 && MayBeEmpty) SetCurrentValue(NumberProperty, null);
        else if (Read(text) is { } number && number >= Smallest && number <= Largest) SetCurrentValue(NumberProperty, number);

        // Anything else falls back to the number that counts, so the field never shows one that does not.
        Show();
    }

    private void Show() => SetCurrentValue(TextProperty, Number?.ToString(CultureInfo.InvariantCulture) ?? "");

    /// <summary>A Persian or Arabic keyboard types digits of its own.</summary>
    private static int? Read(string text)
    {
        var digits = string.Concat(text.Select(sign => char.IsDigit(sign) ? ((int)char.GetNumericValue(sign)).ToString(CultureInfo.InvariantCulture) : sign.ToString()));
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }
}
