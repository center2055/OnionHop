using System.Collections.Immutable;

namespace OnionHop.App.About;

/// <summary>OnionHop itself and what is inside its own files. A test compares this list with the packages it is built with.</summary>
internal static class BuiltIn
{
    private const string Mit = "MIT";

    public static ShippedPart OnionHop { get; } = new("OnionHop", null, "GPL-3.0") { Inside = ["onionhop"] };

    public static ImmutableArray<ShippedPart> Parts { get; } =
    [
        new(".NET", null, Mit) { Inside = ["dotnet", "dotnet-parts"] },
        new("Avalonia", null, Mit) { Inside = ["avalonia"] },
        new("MicroCom", null, Mit) { Inside = ["microcom"] },
        new("SkiaSharp, Skia", null, "MIT, BSD-3-Clause") { Inside = ["skia", "skia-parts"] },
        new("HarfBuzzSharp, HarfBuzz", null, Mit) { Inside = ["skia", "skia-parts"] },
        new("ANGLE", null, "BSD-3-Clause") { Inside = ["angle"] },
        new("Tmds.DBus.Protocol", null, Mit) { Inside = ["tmds-dbus"] },
        new(".NET Community Toolkit", null, Mit) { Inside = ["toolkit", "toolkit-parts"] },
        new("Onest", null, "OFL-1.1") { Inside = ["onest"] },
        new("Vazirmatn", null, "OFL-1.1") { Inside = ["vazirmatn"] },
        new("Material Design Icons", null, "Apache-2.0") { Inside = ["apache"] },
        new("Unicode CLDR", null, "Unicode-3.0") { Inside = ["unicode"] },
        new("OnionHop-Bridges-Collector", null, "AGPL-3.0") { Website = new Uri("https://github.com/center2055/OnionHop-Bridges-Collector/blob/main/LICENSE") },
    ];
}
