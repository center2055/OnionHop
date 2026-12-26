using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;

namespace OnionHop.App.Controls;

/// <summary>The way of the traffic from this computer to the internet, with the words under each stop.</summary>
internal sealed class RouteLine : TemplatedControl
{
    public static readonly StyledProperty<RouteView?> RouteProperty = AvaloniaProperty.Register<RouteLine, RouteView?>(nameof(Route));

    /// <summary>Gets the <see cref="RouteStop"/> that was pressed.</summary>
    public static readonly StyledProperty<ICommand?> StopCommandProperty = AvaloniaProperty.Register<RouteLine, ICommand?>(nameof(StopCommand));

    public RouteView? Route
    {
        get => GetValue(RouteProperty);
        set => SetValue(RouteProperty, value);
    }

    public ICommand? StopCommand
    {
        get => GetValue(StopCommandProperty);
        set => SetValue(StopCommandProperty, value);
    }
}
