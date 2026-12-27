using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OnionHop.App.Look;
using OnionHop.Core;
using OnionHop.Core.Settings;

namespace OnionHop.App.Shell;

/// <summary>The window: its place on the screen, its bar and the keys that work on every page.</summary>
internal sealed class MainWindow : AppWindow
{
    private readonly ShellView _view;
    private readonly CaptionButtons _captions;
    private WindowPlace? _place;

    /// <param name="look">Colours, letters and language.</param>
    /// <param name="model">What the window shows.</param>
    /// <param name="saved">Where it was the last time.</param>
    /// <param name="hasOwnBar">See <see cref="HasOwnBar"/>.</param>
    public MainWindow(AppLook look, ShellViewModel model, WindowPlace? saved, bool hasOwnBar) : base(look)
    {
        Model = model;
        _view = new ShellView { DataContext = model };
        _captions = new CaptionButtons(this);
        Title = Contracts.ProductName;
        Icon = new WindowIcon(AssetLoader.Open(new Uri($"avares://{Contracts.Programs.App}/Assets/OnionHop.ico")));
        Page = _view;
        Cover(_captions);
        HasOwnBar = hasOwnBar;
        model.IsNarrow = Room.IsNarrow;
        model.WantsMenuFolded = saved?.MenuFolded == true;
        Put(saved);
        PositionChanged += (_, _) => NotePlaceLater();
        PropertyChanged += OnOwnPropertyChanged;
        AddHandler(KeyDownEvent, ScrollPage, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, PressStart, RoutingStrategies.Tunnel);
    }

    public ShellViewModel Model { get; }

    /// <summary>
    /// The page goes up to the edge of the window and has the buttons itself. Otherwise the system draws a bar above it. On
    /// Linux it always does, because some desktops leave a window without any buttons (#99).
    /// </summary>
    public bool HasOwnBar
    {
        get;
        set
        {
            field = value;

            // An empty look, or Avalonia adds buttons of its own. It has to be there first: they stay once they are drawn.
            if (value) WindowDecorationsTheme = new ControlTheme(typeof(WindowDrawnDecorations));
            ExtendClientAreaToDecorationsHint = value;
            if (!value) WindowDecorationsTheme = null;
            _captions.IsVisible = value;
            WindowDecorationProperties.SetElementRole(_view.PageBar, value ? WindowDecorationsElementRole.TitleBar : WindowDecorationsElementRole.None);
        }
    }

    /// <summary>Where the window is when it does not fill the screen. Null: nobody knows yet.</summary>
    public WindowPlace? Place => _place is null ? null : _place with { MenuFolded = Model.WantsMenuFolded };

    /// <summary>Brings it to the front, wherever it is: hidden, minimized or behind others.</summary>
    public void BringToFront()
    {
        // The screen that it was on can have been unplugged while it was in the tray.
        if (!IsVisible && !IsOnScreen()) Put(Place);
        Show();
        if (WindowState == WindowState.Minimized) WindowState = Place?.Maximized == true ? WindowState.Maximized : WindowState.Normal;
        Activate();
    }

    protected override void OnRoomChanged()
    {
        // The first time comes while the window is still being made.
        if (Model is not null) Model.IsNarrow = Room.IsNarrow;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        e.Handled = (e.Key, e.KeyModifiers) switch
        {
            (Key.Escape, KeyModifiers.None) when Model.IsMenuOver => Run(() => Model.CloseMenuCommand.Execute(null)),
            ( >= Key.D1 and <= Key.D7, KeyModifiers.Control) => Run(() => Model.OpenCommand.Execute((PageKind)(e.Key - Key.D1))),
            ( >= Key.NumPad1 and <= Key.NumPad7, KeyModifiers.Control) => Run(() => Model.OpenCommand.Execute((PageKind)(e.Key - Key.NumPad1))),
            _ => false,
        };
    }

    /// <summary>A button takes Enter also together with Ctrl, so after a choice from a list this would open the list again.</summary>
    private void PressStart(object? sender, KeyEventArgs e)
    {
        if (e is { Key: Key.Enter, KeyModifiers: KeyModifiers.Control }) e.Handled = Run(() => Model.Home.PressCommand.Execute(null));
    }

    /// <summary>
    /// Every list and every field takes these keys, also with nothing to scroll in it. So in 3.9 some pages could only be
    /// scrolled with the mouse. Here only what really scrolls gets them before the page.
    /// </summary>
    private void ScrollPage(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.PageUp or Key.PageDown) || e.KeyModifiers != KeyModifiers.None) return;
        var inner = (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ScrollViewer>().TakeWhile(scroller => scroller != _view.PageScroll) ?? [];
        if (inner.Any(scroller => scroller.Extent.Height > scroller.Viewport.Height)) return;
        if (e.Key == Key.PageDown) _view.PageScroll.PageDown();
        else _view.PageScroll.PageUp();
        e.Handled = true;
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    /// <summary>Whether somebody could take it by its upper edge and move it. A window at the side of the screen may stay there.</summary>
    private bool IsOnScreen()
    {
        var grip = this.PointToScreen(new Point(ClientSize.Width / 2, 20));
        return Screens.All.Any(screen => screen.WorkingArea.Contains(grip));
    }

    private void Put(WindowPlace? place)
    {
        var screens = Screens.All.Select(screen => new ScreenArea(screen.WorkingArea, screen.Scaling, screen.IsPrimary)).ToList();
        var placing = Placing.On(screens, place, HasOwnBar ? default : Placing.SystemFrame);
        (MinWidth, MinHeight) = (placing.Smallest.Width, placing.Smallest.Height);
        (Width, Height) = (placing.Size.Width, placing.Size.Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (placing.IsMaximized) WindowState = WindowState.Maximized;
        if (placing.Corner is not { } corner) return;
        Position = corner;
        _place = new WindowPlace(corner.X, corner.Y, Width, Height, placing.IsMaximized);
    }

    private void OnOwnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == ClientSizeProperty || change.Property == WindowStateProperty) NotePlaceLater();

        // A window that fills the screen is a little larger than it, and Windows cuts off the rest.
        if (change.Property == OffScreenMarginProperty) Padding = OffScreenMargin;
    }

    /// <summary>While a window is being maximized, its new place comes before the news that it is maximized. So this waits for both.</summary>
    private void NotePlaceLater() => Dispatcher.UIThread.Post(
        () =>
        {
            if (!IsVisible) return;
            if (WindowState == WindowState.Normal) _place = new WindowPlace(Position.X, Position.Y, ClientSize.Width, ClientSize.Height, Maximized: false);
            else if (WindowState != WindowState.Minimized && _place is { } normal) _place = normal with { Maximized = true };
        },
        DispatcherPriority.Background);
}
