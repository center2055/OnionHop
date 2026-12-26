using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core.Bridges;

namespace OnionHop.Core.Planning;

/// <summary>One kind of bridge that Tor recommends for a country. Often without lines, then they come from the known lists.</summary>
internal sealed record KindAdvice(Transport Transport, ImmutableArray<BridgeLine> Lines);

/// <summary>Tor's own list of what works in the countries where a normal connection does not, the best kind first.</summary>
internal sealed class CircumventionMap
{
    private readonly FrozenDictionary<string, ImmutableArray<KindAdvice>> _countries;

    private CircumventionMap(FrozenDictionary<string, ImmutableArray<KindAdvice>> countries, DateTimeOffset asOf)
    {
        _countries = countries;
        AsOf = asOf;
    }

    /// <summary>When this list was taken from Tor.</summary>
    public DateTimeOffset AsOf { get; }

    public ImmutableArray<string> Codes => _countries.Keys;

    /// <summary>Null if the text is damaged or has no advice that this program can follow.</summary>
    public static CircumventionMap? Parse(string json, DateTimeOffset asOf)
    {
        try
        {
            var countries = JsonSerializer.Deserialize(json, PlanningJson.Default.DictionaryStringMapCountry)?
                .Select(country => (Code: country.Key.ToUpperInvariant(), Advice: AdviceIn(country.Value)))
                .Where(country => !country.Advice.IsEmpty)
                .ToFrozenDictionary(country => country.Code, country => country.Advice);
            return countries is { Count: > 0 } ? new CircumventionMap(countries, asOf) : null;
        }
        catch (Exception error) when (error is JsonException or ArgumentException) // The second one is for a country that is there twice.
        {
            return null;
        }
    }

    /// <summary>A copy that was saved long ago must not win over the one of a new version (3.13).</summary>
    public static CircumventionMap Newer(CircumventionMap bundled, CircumventionMap? saved) => saved is not null && saved.AsOf > bundled.AsOf ? saved : bundled;

    /// <summary>Empty if Tor has no advice for the country.</summary>
    public ImmutableArray<KindAdvice> For(string? country) => country is not null && _countries.TryGetValue(country, out var advice) ? advice : [];

    /// <summary>The same kind can be there twice, meek and meek-azure for example. Kinds that V4 does not have are left out.</summary>
    private static ImmutableArray<KindAdvice> AdviceIn(MapCountry? country) =>
    [
        .. from setting in country?.Settings ?? []
           where setting?.Bridges is not null
           let kind = KindOf(setting.Bridges.Type)
           where kind is not null
           let lines = BridgeList.Read(string.Join('\n', setting.Bridges.Lines ?? [])).Where(line => line.Transport == kind)
           group lines by kind.Value into parts
           select new KindAdvice(parts.Key, [.. parts.SelectMany(lines => lines).DistinctBy(line => line.Raw)]),
    ];

    private static Transport? KindOf(string type) => type switch
    {
        "obfs4" => Transport.Obfs4,
        "webtunnel" => Transport.WebTunnel,
        "snowflake" => Transport.Snowflake,
        "meek" or "meek-azure" => Transport.Meek,
        _ => null,
    };
}
