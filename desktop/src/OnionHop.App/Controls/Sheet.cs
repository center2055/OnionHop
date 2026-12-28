using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace OnionHop.App.Controls;

/// <summary>
/// Takes the place of a page for one task, for example to add bridges. It is no window of its own, so nothing can lie behind
/// another one. Escape and the button with the arrow lead back.
/// </summary>
internal sealed class Sheet : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = SettingRow.TitleProperty.AddOwner<Sheet>();

    /// <summary>What to do here, below the title.</summary>
    public static readonly StyledProperty<string?> TextProperty = TextBlock.TextProperty.AddOwner<Sheet>();

    public static readonly StyledProperty<ICommand?> CloseCommandProperty = AvaloniaProperty.Register<Sheet, ICommand?>(nameof(CloseCommand));

    static Sheet() => KeyboardNavigation.TabNavigationProperty.OverrideDefaultValue<Sheet>(KeyboardNavigationMode.Local);

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public ICommand? CloseCommand
    {
        get => GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty) AutomationProperties.SetName(this, Title);

        // A button is switched off while its work runs, or goes with the step before. Then nothing has the keyboard any more,
        // and Escape would not come here.
        if (change.Property == IsKeyboardFocusWithinProperty && !IsKeyboardFocusWithin && IsLoaded) Dispatcher.UIThread.Post(TakeLostFocus, DispatcherPriority.Loaded);
    }

    /// <summary>The button that opened it is gone, and the keyboard must not start again at the top of the window.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        TakeFocus();
    }

    private void TakeLostFocus()
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null) TakeFocus();
    }

    private void TakeFocus()
    {
        if (!IsKeyboardFocusWithin) (FirstIn(Presenter) ?? FirstIn(this))?.Focus();
    }

    private static InputElement? FirstIn(Visual? part) =>
        part?.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(element => element is { Focusable: true, IsEffectivelyEnabled: true, IsEffectivelyVisible: true });

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || CloseCommand is not { } close) return;
        close.Execute(null);
        e.Handled = true;
    }
}
