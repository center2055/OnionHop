using System.Text.Json;

namespace OnionHop.Cli;

/// <summary>The English names of the countries that have relays. 3.13 takes them in the place of the two letters, so they stand in scripts.</summary>
internal static class CountryNames
{
    /// <summary>The two letters, or null if this is no name of a country.</summary>
    public static string? CodeOf(string name)
    {
        // The short names of these two are not in the list.
        if (name.Equals("United States", StringComparison.OrdinalIgnoreCase)) return "US";
        if (name.Equals("United Kingdom", StringComparison.OrdinalIgnoreCase)) return "GB";

        using var file = typeof(CountryNames).Assembly.GetManifestResourceStream("exit-countries.json") ?? throw new InvalidDataException("The list of the countries is not in this program.");
        using var list = JsonDocument.Parse(file);
        return list.RootElement.GetProperty("Countries").EnumerateArray()
            .Where(country => name.Equals(country.GetProperty("CountryName").GetString(), StringComparison.OrdinalIgnoreCase))
            .Select(country => country.GetProperty("CountryCode").GetString()!.ToUpperInvariant())
            .FirstOrDefault();
    }
}
