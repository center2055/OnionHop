using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Controls;

public sealed class StartAndRouteTests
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

    /// <summary>Without the dots below its letters the Persian word for bridge is another word.</summary>
    [AvaloniaTheory]
    [InlineData("route")]
    [InlineData("rows")]
    [InlineData("fields")]
    public void No_text_loses_what_stands_below_its_line(string page) =>
        Assert.DoesNotContain(Stage.Show(() => Gallery.Page(page, "fa"), "fa").GetVisualDescendants().OfType<TextBlock>(), text => text.ClipToBounds);

    [AvaloniaFact]
    public void Only_a_stop_that_opens_something_is_a_button()
    {
        RouteStop? opened = null;
        ImmutableArray<RouteStop> stops = [new(0, "You", "This computer"), new(3, "Exit", "Germany", CanChoose: true)];
        var route = new RouteLine { Route = new RouteView(new RouteDrawing(1), stops), StopCommand = new RelayCommand<RouteStop>(stop => opened = stop) };
        var stage = Stage.Show(() => route);

        var parts = route.GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(["You: This computer", "Exit: Germany"], parts.Select(part => ControlAutomationPeer.CreatePeerForElement(part).GetName()));
        Assert.Equal([AutomationControlType.Text, AutomationControlType.Button], parts.Select(part => ControlAutomationPeer.CreatePeerForElement(part).GetAutomationControlType()));

        stage.Press(PhysicalKey.Tab);
        stage.Press(PhysicalKey.Enter);
        Assert.Equal("Germany", opened?.Value);
    }

    [AvaloniaFact]
    public void The_route_begins_on_the_side_where_reading_begins()
    {
        Assert.True(PlaceOfFirst("de") < 200);
        Assert.True(PlaceOfFirst("fa") > 800);

        static double PlaceOfFirst(string language)
        {
            ImmutableArray<RouteStop> stops = [.. Enumerable.Range(0, 5).Select(place => new RouteStop(place, "Stop", $"{place}"))];
            var route = new RouteLine { Route = new RouteView(new RouteDrawing(1), stops) };
            var stage = Stage.Show(() => route, language);
            var first = route.GetVisualDescendants().OfType<Button>().First();
            return first.TranslatePoint(new Point(first.Bounds.Width / 2, 0), stage)!.Value.X;
        }
    }
}
