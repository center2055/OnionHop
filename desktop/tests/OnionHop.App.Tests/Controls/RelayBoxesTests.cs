using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Controls;

public sealed class RelayBoxesTests
{
    private static readonly RelayRoute Three = new([new(1, "Bridge", "Snowflake", CanChoose: true), new(2, "Middle", "Netherlands"), new(3, "Exit", "Germany", CanChoose: true)]);

    [AvaloniaFact]
    public void Only_a_box_that_opens_something_is_a_button()
    {
        RelayBox? opened = null;
        var relays = new RelayBoxes { Route = Three, ChooseCommand = new RelayCommand<RelayBox>(box => opened = box) };
        var stage = Stage.Show(() => relays);

        var peers = Boxes(relays).Select(ControlAutomationPeer.CreatePeerForElement).ToList();
        Assert.Equal(["Bridge: Snowflake", "Middle: Netherlands", "Exit: Germany"], peers.Select(peer => peer.GetName()));
        Assert.Equal([AutomationControlType.Button, AutomationControlType.Text, AutomationControlType.Button], peers.Select(peer => peer.GetAutomationControlType()));

        // The middle one is passed over.
        stage.Press(PhysicalKey.Tab);
        stage.Press(PhysicalKey.Tab);
        stage.Press(PhysicalKey.Enter);
        Assert.Equal("Germany", opened?.Value);
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("fa")]
    public void The_way_begins_on_the_side_where_reading_begins_and_the_arrows_point_along_it(string language)
    {
        var relays = new RelayBoxes { Route = Three };
        var stage = Stage.Show(() => relays, language);
        var forward = language == "fa" ? -1 : 1;

        var places = Boxes(relays).Select(box => box.TranslatePoint(box.Bounds.WithX(0).WithY(0).Center, stage)!.Value.X * forward).ToList();
        Assert.Equal(places.Order(), places);

        var arrows = Arrows(relays);
        Assert.Equal(2, arrows.Count);
        Assert.All(arrows, arrow => Assert.Equal(forward, Math.Sign(arrow.TransformToVisual(stage)!.Value.M11)));

        // Each stands in the middle between two boxes.
        Assert.All(arrows, (arrow, i) => Assert.Equal((places[i] + places[i + 1]) / 2, arrow.TranslatePoint(new Point(9, 9), stage)!.Value.X * forward, 0.5));
    }

    /// <summary>Green says that the traffic goes this way now (#73).</summary>
    [AvaloniaFact]
    public void The_arrows_are_green_only_when_it_is_certain()
    {
        var relays = new RelayBoxes { Route = Three };
        Stage.Show(() => relays);
        Assert.All(Arrows(relays), arrow => Assert.Equal(Colour("RestBrush"), ColourOf(arrow.Foreground)));

        relays.Route = Three with { IsCertain = true };
        Stage.Settle();
        Assert.All(Arrows(relays), arrow => Assert.Equal(Colour("GreenBrush"), ColourOf(arrow.Foreground)));

        relays.Route = Three;
        Stage.Settle();
        Assert.All(Arrows(relays), arrow => Assert.Equal(Colour("RestBrush"), ColourOf(arrow.Foreground)));

        Color Colour(string key) => ColourOf((IBrush?)relays.FindResource(relays.ActualThemeVariant, key));
    }

    [AvaloniaFact]
    public void A_box_shows_whether_it_is_a_plan_is_being_made_or_went_wrong()
    {
        var relays = new RelayBoxes { Route = new RelayRoute([Three.Boxes[0] with { IsWarm = true }, Three.Boxes[1] with { IsNext = true, IsPlan = true }, Three.Boxes[2]]) };
        Stage.Show(() => relays);

        Assert.Equal([Colour("WarmBrush"), Colour("RunBrush"), Colors.Transparent], Boxes(relays).Select(box => ColourOf(box.BorderBrush)));
        Assert.Equal([Colour("WarmTextBrush"), Colour("SoftBrush"), Colour("TextBrush")], Texts(relays, "Value").Select(text => ColourOf(text.Foreground)));
        Assert.Equal([Colour("WarmTextBrush"), Colour("SoftBrush"), Colour("SoftBrush")], Texts(relays, "Label").Select(text => ColourOf(text.Foreground)));

        Color Colour(string key) => ColourOf((IBrush?)relays.FindResource(relays.ActualThemeVariant, key));
    }

    /// <summary>What changes below the mouse asks to be pressed.</summary>
    [AvaloniaFact]
    public void Only_a_box_that_opens_something_answers_to_the_mouse()
    {
        var relays = new RelayBoxes { Route = Three, ChooseCommand = new RelayCommand(() => { }) };
        var stage = Stage.Show(() => relays);
        var atRest = ColourOf(Boxes(relays)[0].Background);

        Assert.Equal([true, false, true], Boxes(relays).Select(IsAnswering));

        bool IsAnswering(Button box)
        {
            stage.MouseMove(box.TranslatePoint(new Point(20, 20), stage)!.Value);
            Stage.Settle();
            Assert.True(box.IsPointerOver);
            return ColourOf(box.Background) != atRest;
        }
    }

    [AvaloniaFact]
    public void A_single_box_has_the_whole_width_and_the_same_height()
    {
        var relays = new RelayBoxes { Route = Three };
        Stage.Show(() => relays);
        var (three, height) = (Boxes(relays), relays.Bounds.Height);
        Assert.Equal(relays.Bounds.Width, three.Sum(box => box.Bounds.Width) + (2 * relays.Gap), 2.0);

        relays.Route = new RelayRoute([new RelayBox(1, "Tor", "Relays not shown", CanChoose: true)]);
        Stage.Settle();

        Assert.Equal(new Size(relays.Bounds.Width, height), Assert.Single(Boxes(relays)).Bounds.Size);
        Assert.Empty(Arrows(relays));
    }

    private static Color ColourOf(IBrush? brush) => ((ISolidColorBrush)brush!).Color;

    private static List<Button> Boxes(RelayBoxes relays) => [.. relays.GetVisualDescendants().OfType<Button>()];

    private static List<Icon> Arrows(RelayBoxes relays) => [.. relays.GetVisualDescendants().OfType<Icon>().Where(icon => icon.IsEffectivelyVisible)];

    private static IEnumerable<TextBlock> Texts(RelayBoxes relays, string name) => relays.GetVisualDescendants().OfType<TextBlock>().Where(text => text.Name == name);
}
