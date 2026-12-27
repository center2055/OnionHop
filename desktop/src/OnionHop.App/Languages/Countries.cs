using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace OnionHop.App.Languages;

/// <summary>The names of all countries in every language. The system knows them only in its own.</summary>
internal static class Countries
{
    /// <summary>In the order of the columns of the file.</summary>
    private static readonly ImmutableArray<string> Columns = ["en", "de", "fr", "ru", "zh", "fa", "ckb"];

    private static readonly IReadOnlyDictionary<string, string[]> Names = Read();

    /// <summary>The codes, in two large letters.</summary>
    public static IEnumerable<string> All => Names.Keys;

    /// <summary>The name in English if the language has none, and the code of a country that nobody knows.</summary>
    public static string CountryName(this Language language, string code)
    {
        if (!Names.TryGetValue(code.ToUpperInvariant(), out var names)) return code;
        return names.ElementAtOrDefault(Columns.IndexOf(language.Code)) is { Length: > 0 } name ? name : names[0];
    }

    /// <summary>Whether one of the words begins with what was typed. Nobody has to type the dots of an "Ö".</summary>
    public static bool Fits(string name, string typed)
    {
        var (all, start) = (Plain(name), Plain(typed.Trim()));
        return all.StartsWith(start, StringComparison.Ordinal) || all.Split(' ', '-', '(').Any(word => word.StartsWith(start, StringComparison.Ordinal));
    }

    /// <summary>In small letters, without dots and accents, and without the signs that nobody sees between Persian letters.</summary>
    public static string Plain(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormD).Where(sign => char.GetUnicodeCategory(sign) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.Format))).ToLowerInvariant();

    private static Dictionary<string, string[]> Read()
    {
        using var reader = new StreamReader(typeof(Countries).Assembly.GetManifestResourceStream("countries.txt")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line[0] != '#')
            .Select(line => line.TrimEnd('\r').Split('\t'))
            .ToDictionary(parts => parts[0], parts => parts[1..], StringComparer.Ordinal);
    }
}
