using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace OnionHop.App.Controls;

/// <summary>The relays on the way through Tor, each in a box of its own.</summary>
[PseudoClasses(":certain")]
internal sealed class RelayBoxes : TemplatedControl
{
    public static readonly StyledProperty<RelayRoute?> RouteProperty = AvaloniaProperty.Register<RelayBoxes, RelayRoute?>(nameof(Route));

    /// <summary>Between two boxes.</summary>
    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<RelayBoxes, double>(nameof(Gap));

    /// <summary>Gets the <see cref="RelayBox"/> that was pressed.</summary>
    public static readonly StyledProperty<ICommand?> ChooseCommandProperty = AvaloniaProperty.Register<RelayBoxes, ICommand?>(nameof(ChooseCommand));

    public static readonly DirectProperty<RelayBoxes, double> ValueSizeProperty = AvaloniaProperty.RegisterDirect<RelayBoxes, double>(nameof(ValueSize), boxes => boxes.ValueSize);

    /// <summary>No country with an exit needs it below a text size of 150 percent, and there it is as large as a hint at 100.</summary>
    private const double Smallest = 9;

    private const int MostLines = 2;

    /// <summary>The edges of a box, and one point for the rounding.</summary>
    private const double Edges = 3;

    static RelayBoxes()
    {
        AffectsMeasure<RelayBoxes>(RouteProperty, GapProperty);
        RouteProperty.Changed.AddClassHandler<RelayBoxes>((boxes, _) => boxes.PseudoClasses.Set(":certain", boxes.Route?.IsCertain == true));
    }

    public RelayRoute? Route
    {
        get => GetValue(RouteProperty);
        set => SetValue(RouteProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    public ICommand? ChooseCommand
    {
        get => GetValue(ChooseCommandProperty);
        set => SetValue(ChooseCommandProperty, value);
    }

    /// <summary>The size of the letters of all values. The usual one is the FontSize.</summary>
    public double ValueSize { get; private set => SetAndRaise(ValueSizeProperty, ref field, value); }

    /// <summary>
    /// The usual words always fit. With large letters in a small window a long name of a country gets smaller ones instead of
    /// being cut off. All boxes get the same, or they would look different by accident.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var values = Route?.Boxes.Select(box => box.Value).ToList() ?? [];
        var room = ((availableSize.Width + Gap) / Math.Max(1, values.Count)) - Gap - Padding.Left - Padding.Right - Edges;
        var size = FontSize;
        while (size > Smallest && !values.TrueForAll(value => Fits(value, size, room))) size -= 0.5;
        ValueSize = size;
        return base.MeasureOverride(availableSize);
    }

    /// <summary>No word is wider than the room, and there are not too many lines.</summary>
    private bool Fits(string value, double size, double room)
    {
        using var layout = new TextLayout(value, new Typeface(FontFamily, weight: FontWeight.SemiBold), size, foreground: null, textWrapping: TextWrapping.WrapWithOverflow, maxWidth: Math.Max(1, room));
        return layout.Width <= room && layout.TextLines.Count <= MostLines;
    }
}
