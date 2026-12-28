using Avalonia;
using Avalonia.Controls;

namespace OnionHop.App.Controls;

/// <summary>A text or a choice, with its buttons at the end of the line. Where there is no room for both, the buttons stand below it.</summary>
internal sealed class TextAndButtons : Panel
{
    private const double Beside = 16;
    private const double Below = 8;

    /// <summary>How narrow the text may become before the buttons go below it.</summary>
    public double Least { get; set; } = 160;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (text, buttons) = (Children[0], Children[1]);
        text.Measure(Size.Infinity);
        buttons.Measure(Size.Infinity);
        var isBeside = IsBeside(availableSize.Width);
        buttons.Measure(availableSize.WithHeight(double.PositiveInfinity));
        text.Measure(new Size(isBeside ? Math.Max(0, availableSize.Width - End()) : availableSize.Width, double.PositiveInfinity));
        return isBeside
            ? new Size(text.DesiredSize.Width + End(), Math.Max(text.DesiredSize.Height, buttons.DesiredSize.Height))
            : new Size(Math.Max(text.DesiredSize.Width, buttons.DesiredSize.Width), text.DesiredSize.Height + Below + buttons.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (text, buttons) = (Children[0], Children[1]);
        if (IsBeside(finalSize.Width))
        {
            text.Arrange(new Rect(0, 0, Math.Max(0, finalSize.Width - End()), finalSize.Height));
            buttons.Arrange(new Rect(finalSize.Width - buttons.DesiredSize.Width, 0, buttons.DesiredSize.Width, finalSize.Height));
            return finalSize;
        }

        text.Arrange(new Rect(0, 0, finalSize.Width, text.DesiredSize.Height));
        buttons.Arrange(new Rect(0, text.DesiredSize.Height + Below, finalSize.Width, buttons.DesiredSize.Height));
        return finalSize;
    }

    private bool IsBeside(double width) => Math.Min(Children[0].DesiredSize.Width, Least) + End() <= width;

    /// <summary>Without a button the text has the whole line.</summary>
    private double End() => Children[1].DesiredSize.Width is > 0 and var width ? width + Beside : 0;
}
