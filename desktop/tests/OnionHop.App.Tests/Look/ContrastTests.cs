using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Controls;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Look;

/// <summary>Every text can be read: at least 4.5 to 1 between the letters and what lies behind them, also where nothing can be pressed.</summary>
public sealed class ContrastTests
{
    private const double Enough = 4.5;

    public static TheoryData<string, Colours> Pages => [.. from page in Gallery.Pages from theme in new[] { Colours.Dark, Colours.Light } select (page, theme)];

    [AvaloniaTheory]
    [MemberData(nameof(Pages))]
    public void Every_text_of_the_controls_can_be_read(string page, Colours theme)
    {
        var stage = Stage.Show(() => Gallery.Page(page, "en"), theme: theme, height: Gallery.HeightOf(page));

        Assert.Empty(WeakTexts(stage, stage.Picture()));
    }

    [AvaloniaTheory]
    [InlineData(Colours.Dark)]
    [InlineData(Colours.Light)]
    public async Task Every_text_of_the_window_can_be_read(Colours theme)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(theme: theme));
        bench.Window.Show();
        Snapshot[] states = [Snapshots.Off, Snapshots.Connecting, Snapshots.Connected, Snapshots.Reconnecting];
        foreach (var page in new[] { PageKind.Home, PageKind.Logs })
        {
            bench.Window.Model.Page = page;
            foreach (var state in states)
            {
                bench.Tell(state);
                Assert.Empty(WeakTexts(bench.Window, bench.Picture()));
            }
        }
    }

    [AvaloniaTheory]
    [InlineData(Colours.Dark)]
    [InlineData(Colours.Light)]
    public void Every_text_under_the_mouse_can_be_read(Colours theme)
    {
        var stage = Stage.Show(() => Gallery.Page("rows", "en"), theme: theme);
        var controls = stage.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyEnabled).ToList();
        Assert.NotEmpty(controls);

        foreach (var control in controls)
        {
            stage.MouseMove(control.TranslatePoint(control.Bounds.WithX(0).WithY(0).Center, stage)!.Value);
            Assert.True(control.IsPointerOver);
            Assert.Empty(WeakTexts(control, stage.Picture()));
        }
    }

    [AvaloniaFact]
    public void A_weak_text_is_found()
    {
        var stage = Stage.Show(() => new TextBlock { Text = "Too weak", Foreground = new SolidColorBrush(Color.Parse("#6B6D79")) });

        Assert.Equal("Too weak", Assert.Single(WeakTexts(stage, stage.Picture())).Text);
    }

    private static List<(string Text, double Contrast)> WeakTexts(Visual root, WriteableBitmap picture)
    {
        var window = (Window)TopLevel.GetTopLevel(root)!;
        var bytes = Pictures.Bytes(picture);
        var texts = root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(control => control.IsEffectivelyVisible && control.GetSelfAndVisualAncestors().All(part => part.Opacity > 0))
            .Select(control => (Control: control, Text: control switch { TextBlock block => block.Text ?? "", TextPresenter field => field.Text ?? "", _ => "" }))
            .Where(text => text.Text.Length > 0)
            .ToList();

        return
        [
            .. texts
                .Select(text => (text.Text, Contrast: Contrast(LettersOf(text.Control), Behind(text.Control, window, bytes, picture.PixelSize.Width))))
                .Where(text => text.Contrast < Enough),
        ];
    }

    private static Color LettersOf(Control control)
    {
        Assert.All(control.GetSelfAndVisualAncestors(), part => Assert.Equal(1, part.Opacity));
        var brush = control is TextBlock block ? block.Foreground : ((TextPresenter)control).Foreground;
        return ((ISolidColorBrush)brush!).Color;
    }

    /// <summary>The colour that most points around the letters have. So it does not matter what draws it.</summary>
    private static Color Behind(Control control, Window window, byte[] bytes, int width)
    {
        var place = new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(window)!.Value).Intersect(new Rect(window.ClientSize));
        Assert.True(place.Width >= 1 && place.Height >= 1, $"{control} is not in the picture.");
        var points = new Dictionary<(byte Red, byte Green, byte Blue), int>();
        for (var y = (int)place.Top; y < (int)place.Bottom; y++)
        {
            for (var x = (int)place.Left; x < (int)place.Right; x++)
            {
                var start = ((y * width) + x) * 4;
                var colour = (bytes[start], bytes[start + 1], bytes[start + 2]);
                points[colour] = points.GetValueOrDefault(colour) + 1;
            }
        }

        var most = points.MaxBy(point => point.Value).Key;
        return Color.FromRgb(most.Red, most.Green, most.Blue);
    }

    private static double Contrast(Color one, Color other)
    {
        var (light, dark) = (Math.Max(Light(one), Light(other)), Math.Min(Light(one), Light(other)));
        return (light + 0.05) / (dark + 0.05);

        static double Light(Color colour) => (0.2126 * Part(colour.R)) + (0.7152 * Part(colour.G)) + (0.0722 * Part(colour.B));

        static double Part(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
    }
}
