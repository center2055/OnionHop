using Avalonia;
using OnionHop.App.Shell;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Shell;

/// <summary>#67: on small and strongly enlarged screens the buttons of the window were out of reach.</summary>
public sealed class PlacingTests
{
    private static readonly ScreenArea Main = new(new PixelRect(0, 0, 1920, 1040), 1, IsPrimary: true);
    private static readonly ScreenArea Left = new(new PixelRect(-2560, 0, 2560, 1400), 1.25, IsPrimary: false);

    [Fact]
    public void The_first_time_it_stands_in_the_middle_of_the_main_screen()
    {
        var placing = Placing.On([Left, Main], saved: null, frame: default);

        Assert.Equal((new PixelPoint(460, 180), new Size(1000, 680), new Size(760, 560), false), (placing.Corner!.Value, placing.Size, placing.Smallest, placing.IsMaximized));
    }

    [Fact]
    public void It_opens_where_it_was_the_last_time()
    {
        var placing = Placing.On([Main, Left], new WindowPlace(-2000, 100, 900, 700, Maximized: true), frame: default);

        Assert.Equal((new PixelPoint(-2000, 100), new Size(900, 700), true), (placing.Corner!.Value, placing.Size, placing.IsMaximized));
    }

    [Theory]
    [InlineData(5000, 3000)]
    [InlineData(-9000, -9000)]
    [InlineData(int.MaxValue, int.MinValue)]
    public void When_its_screen_is_gone_it_stands_in_the_middle_of_the_main_one(int x, int y) =>
        Assert.Equal(new PixelPoint(510, 170), Placing.On([Main], new WindowPlace(x, y, 900, 700, false), frame: default).Corner);

    [Fact]
    public void What_was_partly_outside_is_moved_back_completely() =>
        Assert.Equal(new PixelPoint(920, 0), Placing.On([Main], new WindowPlace(1700, -50, 1000, 680, false), frame: default).Corner);

    /// <summary>A screen of 1366 by 768 with a scale of 150 percent has less room than the smallest window wants.</summary>
    [Fact]
    public void On_a_screen_without_room_the_window_gets_smaller_than_usual()
    {
        var small = new ScreenArea(new PixelRect(0, 0, 1366, 720), 1.5, IsPrimary: true);

        var placing = Placing.On([small], saved: null, frame: default);

        Assert.Equal((new PixelPoint(0, 0), 480.0, 480.0), (placing.Corner!.Value, placing.Size.Height, placing.Smallest.Height));
        Assert.InRange(placing.Size.Width * 1.5, 760 * 1.5, 1366);
    }

    [Theory]
    [InlineData(10, 10, false)]
    [InlineData(99999, 99999, false)]
    [InlineData(99999, 99999, true)]
    [InlineData(900, 1080, true)]
    public void Whatever_was_saved_all_of_it_is_on_the_screen_with_the_bar_of_the_system(double width, double height, bool hasBar)
    {
        var frame = hasBar ? Placing.SystemFrame : default;

        var placing = Placing.On([Left], new WindowPlace(-300, 900, width, height, false), frame);

        var outside = new Size(placing.Size.Width + frame.Width, placing.Size.Height + frame.Height);
        var place = new PixelRect(placing.Corner!.Value, PixelSize.FromSize(outside, Left.Scaling));
        Assert.True(Left.Free.Contains(place), $"{place}");
        Assert.True(placing.Size.Width >= 760 && placing.Size.Height >= 560);
    }

    /// <summary>Some systems do not tell which screens there are.</summary>
    [Fact]
    public void Without_a_screen_the_system_decides() => Assert.Null(Placing.On([], new WindowPlace(1, 1, 900, 700, false), frame: default).Corner);
}
