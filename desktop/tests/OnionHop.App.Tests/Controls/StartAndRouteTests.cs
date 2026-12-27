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
    public void The_word_on_the_button_fits_in_every_language_and_size()
    {
        foreach (var language in Language.All)
        {
            foreach (var (width, height) in new[] { (1000, 680), (760, 560), (1600, 1000) })
            {
                foreach (var key in new[] { "start.connect", "start.cancel", "start.disconnect" })
                {
                    var button = new StartButton { Content = Texts.Of(language)[key] };
                    Stage.Show(() => button, language.Code, width: width, height: height);
                    var word = button.GetVisualDescendants().OfType<TextBlock>().Single();

                    Assert.False(word.TextLayout.TextLines.Any(line => line.HasCollapsed || line.HasOverflowed), $"{language.Code} {key} at {width}");
                    Assert.True(word.TextLayout.TextLines.Count <= 2 && word.DesiredSize.Height + word.Margin.Top < button.Bounds.Height, $"{language.Code} {key} at {width}");
                }
            }
        }
    }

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
