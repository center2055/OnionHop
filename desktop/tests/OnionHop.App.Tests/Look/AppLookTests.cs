using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using OnionHop.App.Controls;
using OnionHop.App.Tests.Controls;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Look;

public sealed class AppLookTests
{
    /// <summary>In 3.x some controls kept the old colours or the old language until the next start.</summary>
    [AvaloniaTheory]
    [InlineData("de", Colours.Light, 100)]
    [InlineData("fa", Colours.Dark, 100)]
    [InlineData("en", Colours.Light, 150)]
    [InlineData("fa", Colours.Light, 150)]
    public async Task A_change_looks_like_a_start_with_it(string language, Colours theme, int textSize)
    {
        var wanted = Stage.Settings(language, theme, textSize);
        await using var bench = await AppBench.OpenAsync();
        bench.Window.Show();
        bench.Tell(Snapshots.Connecting);
        bench.Picture();
        bench.Data.Settings.Update(_ => wanted);
        var changed = Pictures.Bytes(bench.Picture());

        await using var fresh = await AppBench.OpenAsync(wanted);
        fresh.Window.Show();
        fresh.Tell(Snapshots.Connecting);

        Assert.Equal(Pictures.Bytes(fresh.Picture()), changed);
    }

    [AvaloniaTheory]
    [InlineData("rows")]
    [InlineData("fields")]
    [InlineData("relays")]
    public void Every_control_changes_its_colours_at_once(string page)
    {
        var stage = Stage.Show(() => Gallery.Page(page, "en"), theme: Colours.Dark);
        stage.Picture();
        stage.Look.Apply(Stage.Settings(theme: Colours.Light));

        var changed = Pictures.Bytes(stage.Picture());

        Assert.Equal(Pictures.Bytes(Stage.Show(() => Gallery.Page(page, "en"), theme: Colours.Light).Picture()), changed);
    }

    /// <summary>Without the dots below its letters the Persian word for bridge is another word.</summary>
    [AvaloniaTheory]
    [InlineData("relays")]
    [InlineData("rows")]
    [InlineData("fields")]
    public void No_text_loses_what_stands_below_its_line(string page) =>
        Assert.DoesNotContain(Stage.Show(() => Gallery.Page(page, "fa"), "fa").GetVisualDescendants().OfType<TextBlock>(), text => text.ClipToBounds);

    /// <summary>3.12.1: menus and lists stayed small.</summary>
    [AvaloniaFact]
    public void What_opens_over_the_page_follows_the_text_size_too()
    {
        Assert.Equal(1.5, HeightOfLine(150) / HeightOfLine(100), 1);
        Assert.Equal(1.5, HeightOfTip(150) / HeightOfTip(100), 1);

        static double HeightOfLine(int textSize)
        {
            var box = new ChoiceBox { ItemsSource = Words.In("en").Choices, Value = 1 };
            Stage.Show(() => box, textSize: textSize);
            box.IsDropDownOpen = true;
            Stage.Settle();
            return HeightOnScreen(box.ContainerFromIndex(0)!);
        }

        static double HeightOfTip(int textSize)
        {
            var tip = new TextBlock { Text = "Saves it" };
            var button = new Button { Content = "Save", [ToolTip.TipProperty] = tip };
            Stage.Show(() => button, textSize: textSize);
            ToolTip.SetIsOpen(button, true);
            Stage.Settle();
            return HeightOnScreen(tip);
        }

        static double HeightOnScreen(Visual part) => part.Bounds.Height * part.TransformToVisual((Visual)TopLevel.GetTopLevel(part)!)!.Value.M22;
    }

    [AvaloniaTheory]
    [InlineData("de", "Onest")]
    [InlineData("fa", "Vazirmatn")]
    public void What_opens_over_the_page_has_the_letters_of_the_page(string language, string font)
    {
        var tip = new TextBlock { Text = "Saves it" };
        var field = new TextBox { [ToolTip.TipProperty] = tip };
        var stage = Stage.Show(() => field, language);
        field.ContextFlyout!.ShowAt(field);
        ToolTip.SetIsOpen(field, true);
        Stage.Settle();

        Assert.EndsWith(font, stage.FontFamily.FamilyNames[0]);
        Assert.Equal(stage.FontFamily, tip.FontFamily);
        Assert.Equal(stage.FontFamily, ((MenuFlyout)field.ContextFlyout).Items.OfType<MenuItem>().First().FontFamily);
    }

    [AvaloniaTheory]
    [MemberData(nameof(AllPages))]
    public void Less_movement_stops_every_animation(string page)
    {
        var stage = Stage.Show(() => Gallery.Page(page, "en"));
        foreach (var box in stage.GetVisualDescendants().OfType<ChoiceBox>().ToList()) box.IsDropDownOpen = true;
        var before = Pictures.Bytes(stage.Picture());

        Assert.Empty(Moving(stage));
        for (var i = 0; i < 20; i++) AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.Equal(before, Pictures.Bytes(stage.Picture()));
    }

    [AvaloniaFact]
    public void Otherwise_the_ring_of_the_button_moves()
    {
        var button = new StartButton { Content = "Cancel", Look = StartLook.Working, Percent = 10 };
        var stage = Stage.Show(() => button);

        stage.Look.Apply(Stage.Settings(isStill: false));
        Stage.Settle();

        Assert.NotEmpty(Moving(stage));
    }

    public static TheoryData<string> AllPages => [.. Gallery.Pages];

    private static List<string> Moving(Window window) =>
        [.. window.GetVisualDescendants().OfType<Animatable>().Where(part => part.Transitions is { Count: > 0 }).Select(part => part.GetType().Name)];
}
