using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core.Bridges;

namespace OnionHop.Core.Planning;

/// <summary>How hard a country makes it to reach Tor, from the mildest to the worst, so that the values can be compared.</summary>
internal enum Risk
{
    Unknown,
    Moderate,
    Restricted,
    Severe,
}

/// <summary>
/// What is known about the countries that censor. Built in, because live measurements rate Iran, Russia and China as open.
/// Reads countries.json, which holds the same as the Android app.
/// </summary>
internal sealed class CountryTable
{
    private readonly FrozenDictionary<string, Country> _countries;
    private readonly ILookup<string, string> _countriesOfZone;

    private CountryTable(IEnumerable<Country> countries)
    {
        _countries = countries.ToFrozenDictionary(country => country.Code);
        Codes = [.. countries.Select(country => country.Code)];
        _countriesOfZone = countries.SelectMany(country => country.Zones.Select(zone => (zone, country.Code)))
            .ToLookup(pair => pair.zone, pair => pair.Code, StringComparer.OrdinalIgnoreCase);
    }

    public ImmutableArray<string> Codes { get; }

    /// <summary>The file belongs to the program, so a damaged one is a fault of the build and throws.</summary>
    public static CountryTable Parse(string json)
    {
        var rows = JsonSerializer.Deserialize(json, PlanningJson.Default.CountryRowArray) ?? throw new JsonException("No countries.");
        return new CountryTable([.. rows.Select(row => new Country(
            row.Code, Enum.Parse<Risk>(row.Risk, ignoreCase: true), [.. row.Order.Select(KindOf)], [.. row.TimeZones, .. row.WindowsTimeZones]))]);
    }

    public Risk RiskOf(string? country) => Find(country)?.Risk ?? Risk.Unknown;

    /// <summary>The kinds of bridges to try there, the best one first. Empty for a country nobody has looked at.</summary>
    public ImmutableArray<Transport> OrderOf(string? country) => Find(country)?.Order ?? [];

    /// <summary>The countries with this time zone, which can have a name of Windows or of all others. Windows has one zone for several countries.</summary>
    public IEnumerable<string> CountriesIn(string? timeZone) => _countriesOfZone[timeZone ?? ""];

    /// <summary>Two capital letters, or null if the text is no country.</summary>
    public static string? CodeOf(string? text) => text?.Trim().ToUpperInvariant() is { Length: 2 } code && code.All(char.IsAsciiLetterUpper) ? code : null;

    private Country? Find(string? country) => country is null ? null : _countries.GetValueOrDefault(country);

    private static Transport KindOf(string name) => Enum.GetValues<Transport>().First(kind => kind.TorName() == name);

    private sealed record Country(string Code, Risk Risk, ImmutableArray<Transport> Order, ImmutableArray<string> Zones);
}
