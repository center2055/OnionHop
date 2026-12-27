using System.Collections.Immutable;
using System.Text.Json;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>A country with relays of the Tor network. The page for the exit country is made from these.</summary>
/// <param name="Code">Two capital letters.</param>
/// <param name="Name">In English.</param>
/// <param name="Exits">Relays that let traffic out into the internet. Many countries have none.</param>
public sealed record ExitCountry(string Code, string Name, int Exits)
{
    internal static ImmutableArray<ExitCountry> ReadAll(string json) =>
    [
        .. (JsonSerializer.Deserialize(json, SupplyJson.Default.ExitCountriesFile) ?? throw new JsonException("No countries.")).Countries
            .Select(country => new ExitCountry(country.CountryCode.ToUpperInvariant(), country.CountryName, country.ExitNodes)),
    ];
}

/// <summary>The content of exit-countries.json. It also counts the other relays, which nobody asks for.</summary>
internal sealed record ExitCountriesFile(ExitCountryRow[] Countries);

internal sealed record ExitCountryRow(string CountryCode, string CountryName, int ExitNodes);
