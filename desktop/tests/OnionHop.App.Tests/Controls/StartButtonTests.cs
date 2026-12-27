using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Controls;

public sealed class StartButtonTests
{
    [AvaloniaTheory]
    [InlineData(StartLook.Ready, 50, 0)]
    [InlineData(StartLook.Working, 0, 0)]
    [InlineData(StartLook.Working, 25, 90)]
    [InlineData(StartLook.Working, 250, 360)]
    [InlineData(StartLook.Protected, 0, 360)]
    internal void The_ring_shows_how_far_it_is(StartLook look, double percent, double sweep) =>
        Assert.Equal(sweep, new StartButton { Look = look, Percent = percent }.Sweep);

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public void The_button_can_be_pressed_with_the_keyboard(PhysicalKey key)
    {
        var pressed = 0;
        var stage = Stage.Show(() => new StartButton { Content = "Connect", Command = new RelayCommand(() => pressed++) });

        stage.Press(PhysicalKey.Tab);
        stage.Press(key);

        Assert.Equal(1, pressed);
    }

    /// <summary>3.8.4: the word was cut off in languages with long words.</summary>
    [AvaloniaFact]
    public void The_word_on_the_button_stays_inside_the_ring_in_every_language_and_size()
    {
        foreach (var language in Language.All)
        {
            foreach (var (width, height) in new[] { (1000, 680), (760, 560), (1600, 1000), (600, 500) })
            {
                var button = new StartButton();
                Stage.Show(() => button, language.Code, width: width, height: height);
                var sizes = Texts.Of(language).Keys.Where(key => key.StartsWith("start.", StringComparison.Ordinal)).Select(key => HeightOf(button, Texts.Of(language)[key])).ToList();

                Assert.Equal(3, sizes.Count);
                Assert.InRange(sizes[0], 12, 25);
                Assert.All(sizes, size => Assert.Equal(sizes[0], size, 1));
            }
        }

        static double HeightOf(StartButton button, string text)
        {
            button.Content = text;
            Stage.Settle();
            var word = button.GetVisualDescendants().OfType<TextBlock>().Single(part => part.Name == "Word");
            var place = word.Bounds.WithX(0).WithY(0).TransformToAABB(word.TransformToVisual(button)!.Value);
            var radius = button.Bounds.Width / 2;

            // The feet of the letters stand at four fifths of the line.
            var foot = new Point(place.Right, place.Top + (place.Height * 0.8)) - new Point(radius, radius);
            Assert.True(Math.Sqrt((foot.X * foot.X) + (foot.Y * foot.Y)) < radius - 4, $"{text} leaves the ring of {button.Bounds.Width}.");
            return place.Height;
        }
    }
}
