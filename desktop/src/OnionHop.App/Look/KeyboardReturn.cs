using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace OnionHop.App.Look;

/// <summary>
/// A button that is off while its work runs loses the keyboard, and the next key would begin at the top of the window. It
/// gets the keyboard back when it is on again, unless the user has pressed something else meanwhile.
/// </summary>
internal sealed class KeyboardReturn
{
    private NavigationMethod _method;
    private Button? _waiting;

    public KeyboardReturn(Window window)
    {
        window.AddHandler(InputElement.GotFocusEvent, (_, e) => _method = e.NavigationMethod);
        window.AddHandler(InputElement.LostFocusEvent, OnLost);
        window.AddHandler(InputElement.KeyDownEvent, (_, _) => Forget(), RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerPressedEvent, (_, _) => Forget(), RoutingStrategies.Tunnel);
    }

    private void OnLost(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button { IsEffectivelyEnabled: false } button) return;
        Forget();
        _waiting = button;
        button.PropertyChanged += OnChanged;
    }

    private void OnChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != InputElement.IsEffectivelyEnabledProperty || _waiting is not { IsEffectivelyEnabled: true } button) return;
        Forget();
        button.Focus(_method);
    }

    private void Forget()
    {
        _waiting?.PropertyChanged -= OnChanged;
        _waiting = null;
    }
}
