using Avalonia;
using Avalonia.Controls;

namespace OnionHop.App.Look;

/// <summary>The measures that depend on the room in the window. At a text size of 100 percent, TextScale does the rest.</summary>
internal static class Sizes
{
    public static ResourceDictionary For(Room size)
    {
        var (side, bar, card, gap) = size switch
        {
            { IsSmall: true } => (16.0, 44.0, 14.0, 8.0),
            { IsWide: true } => (32.0, 64.0, 24.0, 16.0),
            _ => (24.0, 56.0, 20.0, 12.0),
        };
        var (route, start) = size switch
        {
            { IsPico: true } => (80.0, 184.0),
            { IsSmall: true } => (184.0, 144.0),
            { IsHuge: true } => (240.0, 208.0),
            { IsWide: true } => (216.0, 184.0),
            _ => (196.0, 160.0),
        };
        var wordTop = Math.Round(start * (size.IsSmall ? 0.715 : 0.65));
        return new ResourceDictionary
        {
            ["MenuWidth"] = size.IsWide ? 232.0 : 200.0,
            ["PageBarHeight"] = bar,
            ["PageTitleSize"] = size.IsSmall ? 22.0 : 28.0,
            ["PageTitlePlace"] = new Thickness(side, 0),
            // The bar for scrolling stands in the margin at the end.
            ["PagePlace"] = new Thickness(side, 0, side - 10, size.IsSmall ? 12 : 20),
            ["PageGap"] = gap,
            ["CardPadding"] = new Thickness(card),
            ["FieldWidth"] = size switch { { IsPico: true } => 176.0, { IsSmall: true } => 208.0, _ => 240.0 },
            ["StartSize"] = start,
            ["StartWordPlace"] = new Thickness(0, wordTop, 0, 0),
            ["StartWordWidth"] = RoomForWord(start / 2, wordTop),
            ["RouteHeight"] = route,
            ["RouteStartsAtButton"] = !size.IsPico,
            ["RouteNotePlace"] = new Thickness(size.IsTiny ? 28 : 36, 0, 0, size.IsSmall ? 34 : 38),
            ["RouteStopsPlace"] = new Thickness(0, size.IsSmall ? 15 : 18, 0, 0),
            ["RouteValueSize"] = size.IsSmall ? 14.0 : 15.0,
            ["RouteLineHeight"] = size.IsSmall ? 17.0 : 19.0,
            ["RelaySize"] = size.IsSmall ? 9.0 : 10.0,
        };
    }

    /// <summary>The width of the circle inside its ring, where the feet of the letters stand.</summary>
    private static double RoomForWord(double radius, double top)
    {
        var (inside, feet) = (radius - 11, top + 19 - radius);
        return Math.Floor(2 * Math.Sqrt((inside * inside) - (feet * feet)));
    }
}
