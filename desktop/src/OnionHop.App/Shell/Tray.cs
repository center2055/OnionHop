using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using OnionHop.App.Look;

namespace OnionHop.App.Shell;

/// <summary>The sign in the tray, with the state and what can be done without the window.</summary>
internal sealed class Tray : IDisposable
{
    /// <summary>In points, as Windows, macOS and the Linux desktops have it.</summary>
    private const int Size = 16, MacSize = 18, LinuxSize = 32;

    private readonly Application _app;
    private readonly AppLook _look;
    private readonly ShellViewModel _model;
    private readonly int _pixels;
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _state = new() { IsEnabled = false };
    private readonly NativeMenuItem _open;
    private readonly NativeMenuItem _press;
    private readonly NativeMenuItem _quit;
    private StateTone? _shown;

    /// <param name="app">Has the sign.</param>
    /// <param name="look">For the texts.</param>
    /// <param name="model">For the state.</param>
    /// <param name="scaling">Of the screen with the bar.</param>
    /// <param name="open">Shows the window.</param>
    /// <param name="quit">Ends the program.</param>
    public Tray(Application app, AppLook look, ShellViewModel model, double scaling, ICommand open, ICommand quit)
    {
        (_app, _look, _model) = (app, look, model);
        _pixels = OperatingSystem.IsWindows() ? (int)Math.Ceiling(Size * scaling) : OperatingSystem.IsMacOS() ? MacSize * 2 : LinuxSize;
        _open = new NativeMenuItem { Command = open };
        _press = new NativeMenuItem { Command = model.Home.PressCommand };
        _quit = new NativeMenuItem { Command = quit };
        _icon = new TrayIcon { Command = open, Menu = [_state, new NativeMenuItemSeparator(), _open, _press, new NativeMenuItemSeparator(), _quit] };
        MacOSProperties.SetIsTemplateIcon(_icon, true);
        Show();
        model.PropertyChanged += OnModelChanged;
        TrayIcon.SetIcons(app, [_icon]);
    }

    public void Dispose()
    {
        _model.PropertyChanged -= OnModelChanged;
        TrayIcon.SetIcons(_app, null);
        _icon.Dispose();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The last one that is told, for a new state and for a new language. Home has heard of both before.
        if (e.PropertyName == nameof(ShellViewModel.StateText)) Show();
    }

    private void Show()
    {
        var state = _look.Texts.Say("tray.state", _model.StateText);
        _icon.ToolTipText = state;
        _state.Header = state;
        _open.Header = _look.Texts["tray.open"];
        _press.Header = _model.Home.StartText;
        _press.IsEnabled = _model.Home.Ui.Start.CanPress;
        _quit.Header = _look.Texts["tray.quit"];
        if (_shown == _model.Tone) return;
        _shown = _model.Tone;
        _icon.Icon = new WindowIcon(TrayPicture.Draw(_model.Tone, _pixels, OperatingSystem.IsMacOS()));
    }
}
