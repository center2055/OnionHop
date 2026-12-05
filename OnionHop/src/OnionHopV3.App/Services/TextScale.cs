using System;
using Avalonia;

namespace OnionHopV3.App.Services;

/// <summary>
/// The "Text size" setting. Only the text grows, not the whole window: scaling the layout would leave
/// the pages too narrow at 150 % unless the window grew with it. Every fixed font size in the app's
/// markup is a "OhFontSize{n}" resource (defaults in V3Theme.axaml); this overrides them, and
/// FluentAvalonia's control font size, in the application resources. At 100 % the overrides are
/// removed, so the defaults apply exactly as before.
/// </summary>
internal static class TextScale
{
    public const int DefaultPercent = 100;

    /// <summary>The steps offered in Settings.</summary>
    public static readonly int[] Steps = [100, 115, 130, 150];

    /// <summary>Every size used through an OhFontSize resource.</summary>
    internal static readonly int[] BaseSizes = [10, 11, 12, 13, 14, 16, 18, 22, 24, 26, 28];

    // FluentAvalonia's default for control text (buttons, combo boxes, text boxes) and for text that
    // sets no size of its own.
    private const string ControlFontSizeKey = "ControlContentThemeFontSize";
    private const double ControlFontSize = 14;

    /// <summary>The current factor, for text built in code (release notes).</summary>
    public static double Factor { get; private set; } = 1.0;

    public static string ResourceKey(int size) => $"OhFontSize{size}";

    public static int Normalize(int? percent) =>
        percent is { } value && Array.IndexOf(Steps, value) >= 0 ? value : DefaultPercent;

    public static double Scaled(double size) => Math.Round(size * Factor, 1);

    public static void Apply(int percent)
    {
        percent = Normalize(percent);
        Factor = percent / 100.0;

        var resources = Application.Current?.Resources;
        if (resources == null)
        {
            return;
        }

        if (percent == DefaultPercent)
        {
            foreach (var size in BaseSizes)
            {
                resources.Remove(ResourceKey(size));
            }

            resources.Remove(ControlFontSizeKey);
            return;
        }

        foreach (var size in BaseSizes)
        {
            resources[ResourceKey(size)] = Scaled(size);
        }

        resources[ControlFontSizeKey] = Scaled(ControlFontSize);
    }
}
