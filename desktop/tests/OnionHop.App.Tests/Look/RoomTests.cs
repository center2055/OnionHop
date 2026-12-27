using OnionHop.App.Look;

namespace OnionHop.App.Tests.Look;

public sealed class RoomTests
{
    /// <summary>The steps of the drawing. Its letters are 16 points wide, and it counts in them.</summary>
    [Theory]
    [InlineData(1000, 680, 1.0, "")]
    [InlineData(760, 560, 1.0, "narrow small")]
    [InlineData(1000, 640, 1.0, "small")]
    [InlineData(1000, 680, 1.5, "narrow small tiny")]
    [InlineData(760, 560, 1.5, "narrow small pico")]
    [InlineData(1300, 800, 1.0, "wide")]
    [InlineData(1500, 950, 1.0, "wide huge")]
    [InlineData(1500, 950, 1.5, "small")]
    public void Large_letters_leave_as_little_room_as_a_small_window(double width, double height, double scale, string words)
    {
        var room = Room.Of(width, height, scale);

        var found = new[] { (room.IsNarrow, "narrow"), (room.IsSmall, "small"), (room.IsTiny, "tiny"), (room.IsPico, "pico"), (room.IsWide, "wide"), (room.IsHuge, "huge") };
        Assert.Equal(words, string.Join(' ', found.Where(one => one.Item1).Select(one => one.Item2)));
    }
}
