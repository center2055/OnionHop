namespace OnionHop.App.Look;

/// <summary>
/// How much room there is. Large letters in a wide window have as little as small ones in a narrow window, so it is counted
/// in letters and not in points.
/// </summary>
/// <param name="IsNarrow">The menu is folded, and when it is opened it lies over the page.</param>
/// <param name="IsSmall">Everything stands closer together.</param>
/// <param name="IsTiny">Large letters in a small window.</param>
/// <param name="IsPico">The parts of Home stand below each other.</param>
/// <param name="IsWide">Everything has more room around it.</param>
/// <param name="IsHuge">The button and what stands beside it have more room too.</param>
internal readonly record struct Room(bool IsNarrow, bool IsSmall, bool IsTiny, bool IsPico, bool IsWide, bool IsHuge)
{
    private const double Letter = 16;

    /// <param name="width">Of the window, without its frame.</param>
    /// <param name="height">Of the window, without its frame.</param>
    /// <param name="scale">1 is a text size of 100 percent.</param>
    public static Room Of(double width, double height, double scale)
    {
        var (wide, high) = (width / (Letter * scale), height / (Letter * scale));
        return new Room(
            IsNarrow: wide < 56,
            IsSmall: wide < 56 || high < 41,
            IsTiny: wide is >= 40 and < 44,
            IsPico: wide < 40,
            IsWide: wide >= 78 && high >= 48,
            IsHuge: wide >= 88 && high >= 55);
    }
}
