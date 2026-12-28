using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OnionHop.App.Look;

/// <summary>
/// A window that follows <see cref="AppLook"/>: the size of the letters makes the whole page larger, and the room that is
/// left decides how close everything stands.
/// </summary>
internal class AppWindow : Window
{
    private readonly AppLook _look;
    private readonly LayoutTransformControl _scaled = new();
    private readonly Panel _layers = new();
    private ResourceDictionary _sizes = [];

    public AppWindow(AppLook look)
    {
        _look = look;
        _layers.Children.Add(_scaled);
        Content = _layers;
        Follow();
        look.PropertyChanged += OnLookChanged;
        _ = new KeyboardReturn(this);
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ClientSizeProperty) Fit(ClientSize);
        };
    }

    /// <summary>How much room there is at the moment.</summary>
    public Room Room { get; private set; }

    /// <summary>The part of the window that grows with the letters.</summary>
    protected Control? Page
    {
        get => _scaled.Child;
        set => _scaled.Child = value;
    }

    /// <summary>For what lies over the page and always has the same size, as the buttons of the window.</summary>
    protected void Cover(Control part) => _layers.Children.Add(part);

    protected override Type StyleKeyOverride => typeof(Window);

    protected override void OnClosed(EventArgs e)
    {
        _look.PropertyChanged -= OnLookChanged;
        base.OnClosed(e);
    }

    /// <summary>Called when there is more or less room than before.</summary>
    protected virtual void OnRoomChanged()
    {
    }

    private void OnLookChanged(object? sender, PropertyChangedEventArgs e) => Follow();

    private void Follow()
    {
        FlowDirection = _look.Direction;
        Classes.Set("moves", _look.Moves);
        _scaled.LayoutTransform = new ScaleTransform(_look.Scale, _look.Scale);
        Fit(ClientSize);
    }

    private void Fit(Size size)
    {
        var room = Room.Of(size.Width, size.Height, _look.Scale);
        if (_sizes.Count > 0 && room == Room) return;
        Room = room;
        var sizes = Sizes.For(room);
        Resources.MergedDictionaries.Remove(_sizes);
        Resources.MergedDictionaries.Add(sizes);
        _sizes = sizes;
        Classes.Set("narrow", room.IsNarrow);
        Classes.Set("small", room.IsSmall);
        Classes.Set("tiny", room.IsTiny);
        Classes.Set("pico", room.IsPico);
        OnRoomChanged();
    }
}
