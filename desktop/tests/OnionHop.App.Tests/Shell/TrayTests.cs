using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Look;
using OnionHop.App.Tests.Start;

namespace OnionHop.App.Tests.Shell;

public sealed class TrayTests
{
    /// <summary>#59: only the colour changed, and on macOS and for many people that is nothing.</summary>
    [AvaloniaTheory]
    [InlineData(16)]
    [InlineData(32)]
    public void Every_state_has_a_shape_of_its_own_even_without_colours(int pixels)
    {
        var pictures = Enum.GetValues<StateTone>().Select(tone => Points(tone, pixels)).ToList();

        for (var i = 0; i < pictures.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                var different = pictures[i].Zip(pictures[j]).Count(pair => Math.Abs(pair.First - pair.Second) > 128);
                Assert.True(different >= pixels * pixels / 40, $"{(StateTone)i} and {(StateTone)j} differ in {different} of {pixels * pixels} points.");
            }
        }
    }

    [AvaloniaFact]
    public async Task The_menu_says_the_state_and_does_the_three_things()
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings("de"));
        bench.Tell(Snapshots.Connected);
        var icon = Assert.Single(TrayIcon.GetIcons(Application.Current!)!);

        Assert.Equal("OnionHop: Verbunden", icon.ToolTipText);
        Assert.Equal(["OnionHop: Verbunden", "OnionHop öffnen", "Trennen", "Beenden"], Items(icon).Select(item => item.Header));

        Items(icon)[2].Command!.Execute(null);
        Assert.Equal("disconnect", bench.Connection.Calls[^1]);
        Items(icon)[1].Command!.Execute(null);
        Assert.True(bench.Window.IsVisible);
        Items(icon)[3].Command!.Execute(null);
        await bench.Ending.RunAsync();
        bench.Settle();
        Assert.True(bench.HasLeft);
    }

    [AvaloniaFact]
    public async Task It_follows_the_state_and_the_language()
    {
        await using var bench = await AppBench.OpenAsync();
        var icon = Assert.Single(TrayIcon.GetIcons(Application.Current!)!);
        var before = icon.Icon;

        bench.Tell(Snapshots.Disconnecting);
        Assert.Equal(("OnionHop: Disconnecting", false), (icon.ToolTipText, Items(icon)[2].IsEnabled));
        bench.Tell(Snapshots.Failed);
        Assert.NotSame(before, icon.Icon);
        bench.Data.Settings.Update(_ => Stage.Settings("de"));
        bench.Settle();
        Assert.Equal(("OnionHop: Keine Verbindung", "Verbinden"), (icon.ToolTipText, Items(icon)[2].Header));
    }

    private static List<NativeMenuItem> Items(TrayIcon icon) => [.. icon.Menu!.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator)];

    /// <summary>How solid each point is.</summary>
    private static byte[] Points(StateTone tone, int pixels)
    {
        using var picture = TrayPicture.Draw(tone, pixels, isTemplate: true);
        var bytes = new byte[pixels * pixels * 4];
        var place = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        picture.CopyPixels(new PixelRect(0, 0, pixels, pixels), place.AddrOfPinnedObject(), bytes.Length, pixels * 4);
        place.Free();
        return [.. bytes.Where((_, index) => index % 4 == 3)];
    }
}
