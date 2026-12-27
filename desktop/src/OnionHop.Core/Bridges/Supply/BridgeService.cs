using System.Collections.Immutable;
using System.Text.Json;
using OnionHop.Core.Net;
using OnionHop.Core.Planning;

namespace OnionHop.Core.Bridges.Supply;

/// <summary>
/// The messages of Tor's service that hands out bridges. Every line of an answer is checked like one that somebody pastes.
/// </summary>
internal static class BridgeService
{
    /// <summary>
    /// How the bridge program reaches the service from a network that blocks it. The server at the first address only passes
    /// bytes on, so the certificate is checked between OnionHop and the service itself.
    /// </summary>
    public const string Targets = "https://1723079976.rsc.cdn77.org|www.cdn77.com+www.phpmyadmin.net+app.datapacket.com";

    private const string Place = "https://bridges.torproject.org/moat/circumvention/";
    private const string Type = "application/vnd.api+json";

    /// <summary>What works in which country.</summary>
    public static WebQuestion Map { get; } = new(new Uri(Place + "map"));

    /// <summary>What Tor Browser has built in now.</summary>
    public static WebQuestion BuiltIn { get; } = new(new Uri(Place + "builtin"));

    /// <summary>Bridges for one country. Null: those for everybody.</summary>
    public static WebQuestion ForCountry(string? country) => new(new Uri(Place + (country is null ? "defaults" : "settings")))
    {
        Body = new WebBody(Type, JsonSerializer.Serialize(new ServiceQuestion(country?.ToLowerInvariant(), ["webtunnel", "snowflake", "obfs4"]), SupplyJson.Default.ServiceQuestion)),
    };

    /// <summary>Asks for a country, and for the bridges for everybody if Tor has nothing special for it.</summary>
    /// <param name="ask">Sends one question.</param>
    /// <param name="country">Two letters. Null: unknown.</param>
    /// <exception cref="WebFailure">The service was not reached or says something else.</exception>
    public static async Task<(ImmutableArray<BridgeLine> Bridges, DateTimeOffset? AsOf)> AskAsync(Func<WebQuestion, Task<WebAnswer>> ask, string? country)
    {
        // Without a country in the question the service guesses one from the address that it sees, and that is not the user's.
        if (country is not null && await ask(ForCountry(country)).ConfigureAwait(false) is var special && BridgesIn(special.Text) is { IsEmpty: false } bridges) return (bridges, special.AsOf);
        var general = await ask(ForCountry(null)).ConfigureAwait(false);
        return (BridgesIn(general.Text) ?? throw new WebFailure("The bridge service says something else"), general.AsOf);
    }

    /// <summary>The bridges in an answer to <see cref="BuiltIn"/>, which has a list for every kind. Null: it is none.</summary>
    public static ImmutableArray<BridgeLine>? BuiltInBridges(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, SupplyJson.Default.DictionaryStringStringArray) is { } kinds ? BridgeList.Read(string.Join('\n', kinds.Values.SelectMany(lines => lines ?? []))) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Null: it is no answer, or an error such as "not found".</summary>
    private static ImmutableArray<BridgeLine>? BridgesIn(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, SupplyJson.Default.ServiceAnswer)?.Settings is { } settings
                ? BridgeList.Read(string.Join('\n', settings.SelectMany(setting => setting?.Bridges?.Lines ?? [])))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

internal sealed record ServiceQuestion(string? Country, string[] Transports);

/// <summary>The settings look like those of a country in the map.</summary>
internal sealed record ServiceAnswer(MapSetting?[]? Settings = null);
