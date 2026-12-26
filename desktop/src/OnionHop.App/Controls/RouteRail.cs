using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OnionHop.App.Controls;

/// <summary>
/// Draws the way of the traffic: it leaves the start button at the left, passes three relays and ends at the internet.
/// </summary>
internal sealed class RouteRail : Control
{
    public static readonly StyledProperty<RouteDrawing?> DrawingProperty = AvaloniaProperty.Register<RouteRail, RouteDrawing?>(nameof(Drawing));
    public static readonly StyledProperty<double> RelaySizeProperty = AvaloniaProperty.Register<RouteRail, double>(nameof(RelaySize), 10);

    /// <summary>In a very narrow window the button stands above the line instead of before it.</summary>
    public static readonly StyledProperty<bool> StartsAtButtonProperty = AvaloniaProperty.Register<RouteRail, bool>(nameof(StartsAtButton), true);

    private const double LineWidth = 10;
    private const double RingWidth = 6;
    private const double DirectHeight = 27;
    private const double ShutGap = 19;
    private const int Internet = 4;
    private static readonly IReadOnlyList<double> Places = [.1, .3, .5, .7, .9];

    static RouteRail() => AffectsRender<RouteRail>(DrawingProperty, RelaySizeProperty, StartsAtButtonProperty);

    public RouteRail() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public RouteDrawing? Drawing
    {
        get => GetValue(DrawingProperty);
        set => SetValue(DrawingProperty, value);
    }

    public double RelaySize
    {
        get => GetValue(RelaySizeProperty);
        set => SetValue(RelaySizeProperty, value);
    }

    public bool StartsAtButton
    {
        get => GetValue(StartsAtButtonProperty);
        set => SetValue(StartsAtButtonProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Drawing is not { } drawing) return;
        var y = Bounds.Height / 2;
        double[] x = [.. Places.Select(place => Math.Round(Bounds.Width * place))];

        if (drawing.HasDirectLine) DrawDirectLine(context, x, y);
        if (drawing.BrokenAt is { } broken) DrawBrokenLine(context, x, y, drawing, broken);
        else DrawLine(context, x, y, drawing);
        if (drawing.IsShut) DrawBar(context, End(x) - ShutGap, y);

        if (drawing.HidesRelays)
        {
            var ring = new Rect(x[1] - RelaySize, y - RelaySize, x[3] - x[1] + (2 * RelaySize), 2 * RelaySize);
            context.DrawRectangle(Brush("CardBrush"), new Pen(StopBrush(drawing, 1), RingWidth), ring, RelaySize, RelaySize);
        }
        else
        {
            for (var stop = 1; stop < Internet; stop++)
            {
                context.DrawEllipse(Brush("CardBrush"), new Pen(StopBrush(drawing, stop), RingWidth), new Point(x[stop], y), RelaySize, RelaySize);
            }
        }

        context.DrawEllipse(Brush("NodeBrush"), null, new Point(x[0], y), 11, 11);
        var end = Brush(drawing.BrokenAt == Internet ? "WarmBrush" : drawing.Tone == RouteTone.Protected ? "GreenBrush" : "RestBrush");
        DrawArrow(context, end, 4, new Point(x[Internet] - 10, y), length: 21, half: 12);
    }

    private static double End(double[] x) => x[Internet] - 11;

    private void DrawLine(DrawingContext context, double[] x, double y, RouteDrawing drawing)
    {
        var (start, end) = (StartsAtButton ? -8 : x[0], End(x));
        DrawHorizontal(context, "RestBrush", start, drawing.IsShut ? end - ShutGap : end, y);
        if (drawing.Reached <= 0) return;

        var isComplete = drawing.Reached >= RouteDrawing.Everything;
        if (!isComplete)
        {
            var (last, part) = ((int)drawing.Reached, drawing.Reached % 1);
            var from = x[last] + (last == 0 ? RelaySize : 0);
            var to = x[last + 1] - (last == 0 ? RelaySize + 4 : 0);
            end = from + ((to - from) * part);
        }

        DrawHorizontal(context, ToneKey(drawing.Tone), start, end, y, isComplete ? PenLineCap.Flat : PenLineCap.Round);
    }

    private void DrawBrokenLine(DrawingContext context, double[] x, double y, RouteDrawing drawing, int broken)
    {
        var cut = broken > 0 ? x[broken] - 27 : x[0] + 30;
        DrawHorizontal(context, "DeadBrush", StartsAtButton ? -8 : x[0], cut, y);
        DrawHorizontal(context, "RestBrush", broken > 0 ? x[broken] : cut + 22, drawing.IsShut ? End(x) - ShutGap : End(x), y);
        DrawBar(context, cut, y);
    }

    /// <summary>Leaves at this computer, passes the relays and arrives by itself.</summary>
    private void DrawDirectLine(DrawingContext context, double[] x, double y)
    {
        var (top, warm) = (y - DirectHeight, Brush("WarmBrush"));
        var line = new PolylineGeometry([new Point(x[0], y), new Point(x[0] + DirectHeight, top), new Point(x[Internet] + 1, top)], isFilled: false);
        context.DrawGeometry(null, new Pen(warm, 3, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);
        DrawArrow(context, warm, 2.5, new Point(x[Internet], top), length: 8, half: 4.5);
    }

    private void DrawHorizontal(DrawingContext context, string brush, double from, double to, double y, PenLineCap cap = PenLineCap.Flat) =>
        context.DrawLine(new Pen(Brush(brush), LineWidth, lineCap: cap), new Point(from, y), new Point(to, y));

    private void DrawBar(DrawingContext context, double x, double y) =>
        context.DrawLine(new Pen(Brush("WarmBrush"), 5, lineCap: PenLineCap.Round), new Point(x, y - 12), new Point(x, y + 12));

    private static void DrawArrow(DrawingContext context, IBrush brush, double line, Point back, double length, double half)
    {
        var arrow = new PolylineGeometry([back.WithY(back.Y - half), back.WithY(back.Y + half), back.WithX(back.X + length)], isFilled: true);
        context.DrawGeometry(brush, new Pen(brush, line, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round), arrow);
    }

    private IBrush StopBrush(RouteDrawing drawing, int stop) => Brush(drawing.BrokenAt switch
    {
        null => drawing.Reached >= stop ? ToneKey(drawing.Tone) : "RestBrush",
        { } broken when broken == stop => "WarmBrush",
        { } broken => stop < broken ? "DeadBrush" : "RestBrush",
    });

    private static string ToneKey(RouteTone tone) => tone switch
    {
        RouteTone.Protected => "GreenBrush",
        RouteTone.Trouble => "WarmBrush",
        _ => "RunBrush",
    };

    /// <summary>Asked for each time, so that it never keeps the colours of the other theme.</summary>
    private IBrush Brush(string key) => (IBrush)this.FindResource(ActualThemeVariant, key)!;
}
