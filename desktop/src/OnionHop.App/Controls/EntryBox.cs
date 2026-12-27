using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Input;

namespace OnionHop.App.Controls;

/// <summary>
/// A field for a port, an address or a name. Always read from left to right and without buttons for one more or one less:
/// in 3.x they covered the number (#79). It counts with Enter or when the field is left, never while somebody types. What is
/// not allowed stays in it, so that it can be put right.
/// </summary>
[PseudoClasses(":wrong")]
internal sealed class EntryBox : TextBox
{
    /// <summary>What counts. The text can be another one while somebody types, and after it was not allowed.</summary>
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<EntryBox, string?>(nameof(Value));

    /// <summary>Gets the text. Then <see cref="Value"/> or <see cref="Problem"/> has to say what became of it.</summary>
    public static readonly StyledProperty<ICommand?> EnterCommandProperty = AvaloniaProperty.Register<EntryBox, ICommand?>(nameof(EnterCommand));

    /// <summary>Why the text does not count. Null: it does.</summary>
    public static readonly StyledProperty<string?> ProblemProperty = AvaloniaProperty.Register<EntryBox, string?>(nameof(Problem));

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public ICommand? EnterCommand
    {
        get => GetValue(EnterCommandProperty);
        set => SetValue(EnterCommandProperty, value);
    }

    public string? Problem
    {
        get => GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(EntryBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty) Show();
        if (change.Property != ProblemProperty) return;
        PseudoClasses.Set(":wrong", Problem is not null);

        // It was put right somewhere else, for example by setting everything back.
        if (Problem is null) Show();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Escape) Show();
        Take();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        Take();
    }

    private void Take()
    {
        if ((Text ?? "") == (Value ?? "") && Problem is null) return;
        EnterCommand?.Execute(Text ?? "");

        // Written as we write it, for example without the blanks around it.
        if (Problem is null) Show();
    }

    private void Show() => SetCurrentValue(TextProperty, Value ?? "");
}
