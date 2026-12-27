using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Core.Settings;

/// <summary>
/// Where the window was when it was closed: the corner in pixels of the screen, the size in the window's own units, as 3.x
/// had it. Both are those of the normal window, also while it fills the screen.
/// </summary>
public sealed record WindowPlace(int X, int Y, double Width, double Height, bool Maximized)
{
    /// <summary>What the user has chosen. The files of 3.x and of older versions do not have it, and there it was open.</summary>
    public bool MenuFolded { get; init; }

    /// <summary>More than any screen has. JSON can also name a number without an end.</summary>
    private const double TooLong = 100_000;

    /// <summary>Null: damaged, or a window that nobody could see.</summary>
    internal static WindowPlace? FromJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, WindowPlaceJson.Default.WindowPlace) is { Width: > 0 and < TooLong, Height: > 0 and < TooLong } place ? place : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal string ToJson() => JsonSerializer.Serialize(this, WindowPlaceJson.Default.WindowPlace) + "\n";
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true, NewLine = "\n")]
[JsonSerializable(typeof(WindowPlace))]
internal sealed partial class WindowPlaceJson : JsonSerializerContext;
