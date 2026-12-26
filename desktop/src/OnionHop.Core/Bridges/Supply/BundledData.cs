using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>
/// The files of desktop/data, which are inside of this program: in a censored network nothing can be fetched before Tor
/// runs. Everybody else gets them from here. They belong to the program, so a damaged one is a fault of the build and throws.
/// </summary>
public static partial class BundledData
{
    /// <summary>In the order of their names.</summary>
    public static ImmutableArray<ExitCountry> ExitCountries { get; } = ExitCountry.ReadAll(Read("exit-countries.json"));

    internal static CountryTable Countries { get; } = CountryTable.Parse(Read("countries.json"));

    /// <summary>What Tor Browser and OnionHop have built in, of several kinds.</summary>
    internal static ImmutableArray<BridgeLine> BuiltIn { get; } = BridgeList.Read(Read("bridges/builtin.txt"));

    /// <summary>The tested public bridges of the day when these files were made.</summary>
    internal static ImmutableArray<BridgeLine> Lists { get; } = [.. PublicLists.Kinds.SelectMany(kind => BridgeList.Read(ListFile(kind)))];

    /// <summary>That day. The map of the countries has no date in it, and is fetched together with the lists.</summary>
    internal static DateTimeOffset AsOf { get; } = PublicLists.Kinds.Max(kind => DateIn(ListFile(kind)));

    internal static CircumventionMap Advice { get; } =
        CircumventionMap.Parse(Read("circumvention-map.json"), AsOf) ?? throw new InvalidDataException("The map of the countries is damaged.");

    /// <summary>Whether a relay there lets traffic out into the internet, as far as this program knows.</summary>
    /// <param name="code">Two letters, large or small.</param>
    public static bool HasExit(string code) =>
        ExitCountries.Any(country => country.Exits > 0 && country.Code.Equals(code, StringComparison.OrdinalIgnoreCase));

    private static string ListFile(Transport kind) => Read($"bridges/{PublicLists.NameOf(kind)}.txt");

    private static DateTimeOffset DateIn(string list) => DateTimeOffset.ParseExact(
        Date().Match(list.Split('\n')[0]).Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static string Read(string name)
    {
        using var file = typeof(BundledData).Assembly.GetManifestResourceStream(name) ?? throw new InvalidDataException($"{name} is not in this program.");
        using var reader = new StreamReader(file, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [GeneratedRegex("[0-9]{4}-[0-9]{2}-[0-9]{2}")]
    private static partial Regex Date();
}
