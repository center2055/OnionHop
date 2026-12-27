using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Controls;

public sealed class ButtonTests
{
    /// <summary>A margin inside of a button once pushed all words up, and in a wide button also to the left.</summary>
    [AvaloniaTheory]
    [InlineData(double.NaN)]
    [InlineData(300)]
    public void The_words_stand_in_the_middle(double width)
    {
        var button = new Button { Content = "Bridges", Width = width };
        var stage = Stage.Show(() => new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { button } });

        var words = button.GetVisualDescendants().OfType<TextBlock>().Single();
        var middle = words.TranslatePoint(new Point(words.TextLayout.Width / 2, words.TextLayout.Height / 2), button)!.Value;

        Assert.InRange(middle.X, (button.Bounds.Width / 2) - 1, (button.Bounds.Width / 2) + 1);
        Assert.InRange(middle.Y, (button.Bounds.Height / 2) - 0.5, (button.Bounds.Height / 2) + 0.5);
        stage.Close();
    }
}
