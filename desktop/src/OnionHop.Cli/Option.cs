using System.Collections.Immutable;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.Cli;

/// <summary>One option of connect.</summary>
/// <param name="Name">Without the two dashes, in small letters.</param>
/// <param name="Values">What can stand behind it, for the help and for a mistake, such as "proxy or tun".</param>
/// <param name="Read">Gives the one word that the rest of the program knows for a value, or null if there is no such value.</param>
/// <param name="Help">One line. Empty for an option that is only kept for old scripts.</param>
internal sealed record Option(string Name, string Values, Func<string, string?> Read, string Help)
{
    public const string On = "on", Off = "off";

    private static readonly IReadOnlyList<string> WordsForOn = ["on", "true", "yes", "y", "1"];
    private static readonly IReadOnlyList<string> WordsForOff = ["off", "false", "no", "n", "0"];
    private static readonly AppSettings Anything = AppSettings.New(Systems.Current);

    public ImmutableArray<string> OtherNames { get; init; } = [];

    /// <summary>It can stand alone and means "on" then.</summary>
    public bool IsSwitch { get; init; }

    /// <summary>For what 3.x had and V4 does not: what happens instead. Gets the word from <see cref="Read"/>, null if nothing has to be said.</summary>
    public Func<string, string?> Warning { get; init; } = _ => null;

    public static Option Switch(string name, string help) => new(name, "on or off", ReadSwitch, help) { IsSwitch = true };

    /// <param name="name">The name.</param>
    /// <param name="values">For the help.</param>
    /// <param name="words">Each entry is a word, or several for the same thing with the one that counts in front, such as "auto|automatic".</param>
    /// <param name="help">For the help.</param>
    public static Option Choice(string name, string values, ImmutableArray<string> words, string help) =>
        new(name, values, text => words.Select(word => word.Split('|')).FirstOrDefault(word => word.Contains(text, StringComparer.OrdinalIgnoreCase))?[0], help);

    /// <summary>Has the values of a setting. The words for "nothing chosen" are those of 3.x.</summary>
    public static Option Of(Setting setting, string name, string values, string help) => new(
        name, values, text => IsNothing(text) ? "auto" : Anything.WithText(setting, text)?.TextOf(setting), help);

    /// <summary>The same, and the country can have its English name.</summary>
    public static Option Country(Setting setting, string name, string values, string help)
    {
        var letters = Of(setting, name, values, help);
        return letters with { Read = text => letters.Read(text) ?? (CodeOf(text) is { } code ? letters.Read(code) : null) };
    }

    /// <summary>Was in 3.x and does nothing any more, whatever stands behind it.</summary>
    public static Option Gone(string name, string why) => new(name, "", text => text, "") { IsSwitch = true, Warning = _ => $"--{name} is not needed any more: {why}" };

    /// <summary>Null: neither on nor off.</summary>
    public static string? ReadSwitch(string text) =>
        WordsForOn.Contains(text, StringComparer.OrdinalIgnoreCase) ? On : WordsForOff.Contains(text, StringComparer.OrdinalIgnoreCase) ? Off : null;

    /// <summary>3.13 takes the English names too, so they stand in scripts. The short names of two countries are not in the list.</summary>
    private static string? CodeOf(string name) => name.ToLowerInvariant() switch
    {
        "united states" => "US",
        "united kingdom" => "GB",
        _ => BundledData.ExitCountries.FirstOrDefault(country => country.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Code,
    };

    private static bool IsNothing(string text) => text.ToLowerInvariant() is "auto" or "automatic" or "any" or "*" or "off" or "none";
}
