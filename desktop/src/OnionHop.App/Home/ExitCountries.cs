using System.Text.Json;

namespace OnionHop.App.Home;

/// <summary>In how many countries Tor has exits, from the list that comes with OnionHop. Tor itself knows the newest one.</summary>
internal static class ExitCountries
{
    /// <summary>The code in two large letters, and the number of exits there. Never zero.</summary>
    public static IReadOnlyDictionary<string, int> Read()
    {
        using var file = typeof(ExitCountries).Assembly.GetManifestResourceStream("exit-countries.json")!;
        using var json = JsonDocument.Parse(file);
        return json.RootElement.GetProperty("Countries").EnumerateArray()
            .Select(country => (Code: country.GetProperty("CountryCode").GetString()!.ToUpperInvariant(), Exits: country.GetProperty("ExitNodes").GetInt32()))
            .Where(country => country.Exits > 0 && Languages.Countries.All.Contains(country.Code))
            .ToDictionary(country => country.Code, country => country.Exits, StringComparer.Ordinal);
    }
}
