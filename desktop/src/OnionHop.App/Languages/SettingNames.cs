using System.Collections.Immutable;

namespace OnionHop.App.Languages;

/// <summary>
/// Other words by which a setting is found: the names that it had in OnionHop 3 in all its languages, and plain words for
/// what it does. Also what became of settings that are gone.
/// </summary>
/// <param name="Key">Of the setting, or a word of our own for what is gone or comes later.</param>
/// <param name="Names">In the order of the languages. An empty one is the same as in English.</param>
internal sealed record SettingNames(string Key, ImmutableArray<string> Names)
{
    /// <summary>In the order of the columns of the file.</summary>
    private static readonly ImmutableArray<string> Columns = ["en", "de", "fr", "ru", "zh", "fa", "ckb", "azb"];

    public static ImmutableArray<SettingNames> All { get; } = Read();

    public string In(Language language) => Names.ElementAtOrDefault(Columns.IndexOf(language.Code)) is { Length: > 0 } name ? name : Names[0];

    private static ImmutableArray<SettingNames> Read()
    {
        using var reader = new StreamReader(typeof(SettingNames).Assembly.GetManifestResourceStream("setting-names.txt")!);
        return
        [
            .. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(line => line[0] != '#')
                .Select(line => line.TrimEnd('\r').Split('\t'))
                .Select(parts => new SettingNames(parts[0], [.. parts[1..]])),
        ];
    }
}
