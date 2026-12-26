using Avalonia;
using OnionHop.Core.Settings;

namespace OnionHop.App.Shell;

/// <summary>One screen: the part that the bars of the system leave, in pixels, and how many pixels a point has.</summary>
internal sealed record ScreenArea(PixelRect Free, double Scaling, bool IsPrimary);

/// <summary>Where the window opens.</summary>
/// <param name="Corner">In pixels of the screen. Null: the system decides.</param>
/// <param name="Size">In points.</param>
/// <param name="Smallest">Smaller than usual on a screen that has no room for more.</param>
/// <param name="IsMaximized">It fills the screen, and the place is that of the window when it does not.</param>
internal sealed record Placing(PixelPoint? Corner, Size Size, Size Smallest, bool IsMaximized)
{
    public static readonly Size Usual = new(1000, 680);

    /// <summary>The smallest one that the page was drawn for.</summary>
    public static readonly Size UsualSmallest = new(760, 560);

    /// <summary>
    /// Always completely on a screen that is there. The saved one can be on a screen that has been unplugged, and a small or
    /// strongly enlarged screen can have less room than the window wants, so its buttons were out of reach (#67).
    /// </summary>
    public static Placing On(IReadOnlyList<ScreenArea> screens, WindowPlace? saved)
    {
        var size = saved is null ? Usual : new Size(saved.Width, saved.Height);
        if (screens.Count == 0) return new Placing(null, Larger(size, UsualSmallest), UsualSmallest, saved?.Maximized == true);

        var last = saved is null ? null : screens.MaxBy(screen => Shared(screen, saved)) is { } best && Shared(best, saved) > 0 ? best : null;
        var target = last ?? screens.FirstOrDefault(screen => screen.IsPrimary) ?? screens[0];
        var room = new Size(target.Free.Width / target.Scaling, target.Free.Height / target.Scaling);
        var smallest = Smaller(UsualSmallest, room);
        size = Smaller(Larger(size, smallest), room);

        var pixels = PixelSize.FromSize(size, target.Scaling);
        var (left, top) = (target.Free.Width - pixels.Width, target.Free.Height - pixels.Height);
        var corner = last is null
            ? target.Free.Position + new PixelVector(Math.Max(left, 0) / 2, Math.Max(top, 0) / 2)
            : new PixelPoint(Within(saved!.X, target.Free.X, left), Within(saved.Y, target.Free.Y, top));
        return new Placing(corner, size, smallest, saved?.Maximized == true);
    }

    private static int Within(int wanted, int start, int room) => Math.Clamp(wanted, start, start + Math.Max(room, 0));

    /// <summary>How much of the window was on this screen.</summary>
    private static long Shared(ScreenArea screen, WindowPlace place)
    {
        var shared = screen.Free.Intersect(new PixelRect(new PixelPoint(place.X, place.Y), PixelSize.FromSize(new Size(place.Width, place.Height), screen.Scaling)));
        return (long)shared.Width * shared.Height;
    }

    private static Size Smaller(Size one, Size other) => new(Math.Min(one.Width, other.Width), Math.Min(one.Height, other.Height));

    private static Size Larger(Size one, Size other) => new(Math.Max(one.Width, other.Width), Math.Max(one.Height, other.Height));
}
