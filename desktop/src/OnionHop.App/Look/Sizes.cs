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
        var (words, address, headline, headlineHeight) = size switch
        {
            { IsTiny: true } => (108.0, 208.0, 19.0, 24.0),
            { IsPico: true } => (100.0, double.NaN, 19.0, 24.0),
            { IsSmall: true } => (88.0, 208.0, 19.0, 24.0),
            { IsHuge: true } => (112.0, 288.0, 26.0, 38.0),
            { IsWide: true } => (104.0, 272.0, 24.0, 32.0),
            _ => (98.0, 232.0, 22.0, 28.0),
        };
        var (strip, aboveStrip) = size switch
        {
            { IsPico: true } => (120.0, 4.0),
            { IsSmall: true } => (48.0, 4.0),
            { IsWide: true } => (68.0, 16.0),
            _ => (58.0, 8.0),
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
            ["RouteNotePlace"] = new Thickness(size.IsPico ? 20 : size.IsTiny ? 28 : 36, 0, 0, size.IsSmall ? 34 : 38),
            ["RouteStopsPlace"] = new Thickness(0, size.IsSmall ? 15 : 18, 0, 0),
            ["RouteValueSize"] = size.IsSmall ? 14.0 : 15.0,
            ["RouteLineHeight"] = size.IsSmall ? 17.0 : 19.0,
            ["RelaySize"] = size.IsSmall ? 9.0 : 10.0,
            ["WordsHeight"] = words,
            ["HeadlineSize"] = headline,
            ["HeadlineHeight"] = headlineHeight,
            ["SentenceSize"] = size.IsSmall ? 13.0 : 14.0,
            ["SentenceHeight"] = size.IsSmall ? 18.0 : 20.0,
            ["AddressWidth"] = address,
            ["AddressPlace"] = size.IsPico ? new Thickness(14, 0, 0, 0) : new Thickness(size.IsSmall ? 12 : 20, 0, 0, 0),
            ["AddressPadding"] = new Thickness(14, size.IsSmall ? 2 : 6, 6, size.IsSmall ? 5 : 8),
            ["RoutePlace"] = size.IsPico ? new Thickness(0, 32, 0, 56) : new Thickness(0, size.IsWide ? 12 : size.IsSmall ? 4 : 8, -8, 0),
            ["StartPlace"] = new Thickness(0, size.IsPico ? 0 : size.IsWide ? 12 : size.IsSmall ? 4 : 8, 0, 0),
            ["HelpPlace"] = size switch
            {
                // Below the address.
                { IsPico: true } => new Thickness(14, 94, 0, 0),
                { IsTiny: true } => new Thickness(16, 0, 0, 0),
                { IsSmall: true } => new Thickness(36, 0, 0, 0),
                _ => new Thickness(36, 2, 0, 0),
            },
            ["HelpPadding"] = size.IsTiny ? new Thickness(8.5, 0.5) : size.IsSmall ? new Thickness(10.5, 0.5) : new Thickness(12.5, 2.5),
            ["HelpHeight"] = size.IsSmall ? 30.0 : 34.0,

            // From one side of the card to the other, over its padding.
            ["StripPlace"] = new Thickness(-card, aboveStrip, -card, -card),
            ["StripPadding"] = new Thickness(card, 0),
            ["StripHeight"] = strip,
            ["StripGap"] = size.IsTiny ? 6.0 : size.IsSmall ? 8.0 : 12.0,
            ["SessionGap"] = size.IsSmall ? 10.0 : 14.0,
            ["TriesNameWidth"] = size.IsSmall ? 94.0 : 100.0,
            ["TriesNamePlace"] = new Thickness(0, 0, size.IsSmall ? 8 : 12, 0),
            ["ChoicesPlace"] = new Thickness(0, size.IsSmall ? -6 : -10, 0, 0),
            ["ChoicesHeadPlace"] = new Thickness(0, 0, 0, size.IsWide ? 10 : 6),
            ["PicksGap"] = size.IsSmall ? 10.0 : 14.0,
            ["PickHeight"] = size.IsSmall ? 32.0 : 36.0,
            ["PickPadding"] = size.IsTiny ? new Thickness(8, 0, 6, 0) : new Thickness(12, 0),
            ["PickTitlePlace"] = new Thickness(0, 0, 0, size.IsSmall ? 1 : 4),
            ["PickHintSize"] = size.IsSmall ? 12.0 : 13.0,
            ["PickHintHeight"] = size.IsSmall ? 17.0 : 18.0,
            ["PickHintPlace"] = new Thickness(0, size.IsSmall ? 2 : 5, 0, 0),
            ["SwitchPlace"] = new Thickness(-card, size.IsSmall ? 6 : 13, -card, -card),
            ["SwitchPadding"] = new Thickness(card, size.IsSmall ? 3 : 5),
            ["SwitchHeight"] = size.IsPico || size.IsTiny ? 64.0 : size.IsSmall ? 44.0 : 54.0,
        };
    }

    /// <summary>The width of the circle inside its ring, where the feet of the letters stand.</summary>
    private static double RoomForWord(double radius, double top)
    {
        var (inside, feet) = (radius - 8, top + 19 - radius);
        return Math.Floor(2 * Math.Sqrt((inside * inside) - (feet * feet)));
    }
}
