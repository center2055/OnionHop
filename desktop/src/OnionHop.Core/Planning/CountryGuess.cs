using System.Collections.Immutable;

namespace OnionHop.Core.Planning;

/// <summary>What a computer knows about its country without asking anybody (3.9). In the countries that matter, asking is blocked too.</summary>
internal sealed record CountrySignals(
    // What the user said.
    string? Chosen,
    // What they said the last time, or what 3.x once found out.
    string? Remembered,
    // The id of TimeZoneInfo.Local.
    string? TimeZone,
    // The names of the cultures for language and region, such as fa-IR.
    ImmutableArray<string> Languages);

internal enum CountrySource
{
    Chosen,
    Remembered,
    TimeZone,
    Language,
}

/// <summary>The country to plan for.</summary>
internal sealed record CountryGuess(string Code, CountrySource Source)
{
    /// <summary>
    /// What the user said counts alone. If the others disagree, the most censored country counts: a wrong "censored" costs a
    /// slower start, a wrong "open" shows the provider that Tor is used. Null if nothing tells.
    /// </summary>
    public static CountryGuess? From(CountrySignals signals, CountryTable countries)
    {
        if (CountryTable.CodeOf(signals.Chosen) is { } chosen) return new CountryGuess(chosen, CountrySource.Chosen);

        ImmutableArray<string> regions = [.. signals.Languages.Select(RegionOf).OfType<string>()];
        var inZone = countries.CountriesIn(signals.TimeZone).ToList();
        IEnumerable<CountryGuess> guesses =
        [
            .. CountryTable.CodeOf(signals.Remembered) is { } remembered ? [new CountryGuess(remembered, CountrySource.Remembered)] : Array.Empty<CountryGuess>(),
            // Where one zone covers several countries, the region of the computer decides between them.
            .. (inZone.Exists(regions.Contains) ? inZone.Where(regions.Contains) : inZone).Select(code => new CountryGuess(code, CountrySource.TimeZone)),
            .. regions.Select(code => new CountryGuess(code, CountrySource.Language)),
        ];
        return guesses.MaxBy(guess => countries.RiskOf(guess.Code)); // The first of equal ones, and they stand in the order of trust.
    }

    /// <summary>The part of zh-Hans-CN that names a country.</summary>
    private static string? RegionOf(string culture) => culture.Split('-', '_').Skip(1).Select(part => part.Length == 2 ? CountryTable.CodeOf(part) : null).FirstOrDefault(code => code is not null);
}
