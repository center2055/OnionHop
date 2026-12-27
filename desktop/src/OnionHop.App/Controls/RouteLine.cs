using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace OnionHop.App.Controls;

/// <summary>The way of the traffic from this computer to the internet, with the words under each stop.</summary>
internal sealed class RouteLine : TemplatedControl
{
    public static readonly StyledProperty<RouteView?> RouteProperty = AvaloniaProperty.Register<RouteLine, RouteView?>(nameof(Route));

    /// <summary>Gets the <see cref="RouteStop"/> that was pressed.</summary>
    public static readonly StyledProperty<ICommand?> StopCommandProperty = AvaloniaProperty.Register<RouteLine, ICommand?>(nameof(StopCommand));

    public static readonly DirectProperty<RouteLine, double> LabelSizeProperty = AvaloniaProperty.RegisterDirect<RouteLine, double>(nameof(LabelSize), line => line.LabelSize);
    public static readonly DirectProperty<RouteLine, double> ValueSizeProperty = AvaloniaProperty.RegisterDirect<RouteLine, double>(nameof(ValueSize), line => line.ValueSize);

    private const int Places = 5;
    private const double UsualLabelSize = 13;

    /// <summary>Only so little room at a text size of 150 percent needs it, and there it is almost 13 points of the screen.</summary>
    private const double Smallest = 8.5;

    /// <summary>What stands left and right of the words of a stop, and one point because letters do not shrink evenly.</summary>
    private const double Edges = 9;

    static RouteLine() => AffectsMeasure<RouteLine>(RouteProperty);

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

    /// <summary>The size of the letters of all labels, and of what the internet sees.</summary>
    public double LabelSize { get; private set => SetAndRaise(LabelSizeProperty, ref field, value); } = UsualLabelSize;

    /// <summary>The size of the letters of all values. The usual one is the FontSize.</summary>
    public double ValueSize { get; private set => SetAndRaise(ValueSizeProperty, ref field, value); }

    /// <summary>
    /// A long word, as Ausgangsrelay, gets smaller letters instead of being cut in two. All stops get the same, or they would
    /// look different by accident.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var stops = Route?.Stops ?? [];
        var place = availableSize.Width / Places;
        var labels = stops.Select(stop => (stop, Line(stop.Label)));
        var values = stops.Select(stop => (stop, LongestWord(stop.Value))).ToLookup(value => value.stop.IsInternet);
        LabelSize = Fitting(UsualLabelSize, labels.Concat(values[true]));
        ValueSize = Fitting(FontSize, values[false]);
        return base.MeasureOverride(availableSize);

        double Fitting(double usual, IEnumerable<(RouteStop Stop, double Width)> texts)
        {
            var size = texts.Select(text => ((place * text.Stop.Width) - Edges) / text.Width).Append(usual).Min();
            return Math.Max(Smallest, Math.Floor(size * 4) / 4);
        }
    }

    private double Line(string text) => WidthOf(text, TextWrapping.NoWrap);

    /// <summary>Without any room every word gets a line of its own.</summary>
    private double LongestWord(string text) => WidthOf(text, TextWrapping.WrapWithOverflow);

    /// <summary>With letters of the size 1.</summary>
    private double WidthOf(string text, TextWrapping wrapping)
    {
        using var layout = new TextLayout(text, new Typeface(FontFamily, weight: FontWeight.SemiBold), UsualLabelSize, foreground: null, textWrapping: wrapping, maxWidth: wrapping == TextWrapping.NoWrap ? double.PositiveInfinity : 1);
        return Math.Max(1, layout.Width) / UsualLabelSize;
    }
}
