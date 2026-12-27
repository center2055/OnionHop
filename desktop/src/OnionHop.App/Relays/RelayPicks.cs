using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Home;
using OnionHop.App.Languages;
using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Relays;

namespace OnionHop.App.Relays;

/// <summary>Which relay of the way is chosen.</summary>
internal enum RelayEnd
{
    Exit,
    First,
}

/// <summary>What the two lists are made from.</summary>
/// <param name="List">Can be empty. Then the countries come from the list in the program, and there are no single relays.</param>
/// <param name="End">Only relays that the network uses for this are offered.</param>
/// <param name="Relay">The chosen one, by its fingerprint.</param>
/// <param name="Country">The chosen one, if there is no chosen relay.</param>
/// <param name="Clicked">The country that was clicked last. It stays open as long as the search has it.</param>
/// <param name="Search">What was typed.</param>
/// <param name="IsArtiHop">It can be told a country for the exit, but no single relay and nothing about the first one.</param>
internal sealed record RelayQuery(RelayList List, RelayEnd End, string? Relay, string? Country, string? Clicked, string Search, bool IsArtiHop);

/// <summary>The two lists of the page Relays, with what is marked in them.</summary>
/// <param name="Countries">Without a search "Automatic" is the first.</param>
/// <param name="Country">The code, nothing for "Automatic", or the fingerprint of a relay that is not in the list.</param>
/// <param name="Open">Its relays stand in the other list. Null: none is.</param>
/// <param name="Relays">The first line leaves the choice to Tor.</param>
/// <param name="Relay">The fingerprint, or nothing for the first line. Null: neither is chosen.</param>
/// <param name="IsRelayHit">The search has found relays and not the name of a country.</param>
internal sealed record RelayPicks(ImmutableArray<Choice> Countries, object Country, string? Open, ImmutableArray<Choice> Relays, object? Relay, bool IsRelayHit)
{
    /// <summary>With fewer signs almost every fingerprint would be one that begins like that.</summary>
    private const int ShortestPrint = 4;

    public static RelayPicks Of(RelayQuery query, Texts texts)
    {
        var typed = query.Search.Trim();
        var usable = Usable(query.List, query.End).ToList();
        var chosen = usable.Find(relay => relay.Fingerprint == query.Relay);
        var country = query.Relay is null ? query.Country : chosen?.Country;
        var found = typed.Length == 0 ? [] : usable.Where(relay => IsMeant(relay, typed)).ToHashSet();
        var places = found.Select(relay => relay.Country).ToHashSet(StringComparer.Ordinal);
        var hits = CountriesOf(query, country, texts.Language).Where(hit => Languages.Countries.Fits(hit.Name, typed) || places.Contains(hit.Code)).ToList();

        var open = hits.Find(hit => hit.Code == query.Clicked) ?? (typed.Length > 0 ? hits.FirstOrDefault() : hits.Find(hit => hit.Code == country));
        var isWhole = open is not null && Languages.Countries.Fits(open.Name, typed);
        var relays = open is null || query.IsArtiHop ? [] : usable.Where(relay => relay.Country == open.Code && (isWhole || found.Contains(relay)));
        return new RelayPicks(
            [.. typed.Length > 0 ? [] : Always(query.Relay is not null && chosen is null ? query.Relay : null, texts), .. hits.Select(hit => new Choice(hit.Code, hit.Name, Aside: texts.Language.Number(hit.Count)))],
            country ?? query.Relay ?? "",
            open?.Code,
            open is null ? [] : [new Choice("", texts.Say("relays.any", open.Name), texts["relays.anyHint"]), .. relays.OrderByDescending(relay => relay.Speed).ThenBy(relay => relay.Name, StringComparer.OrdinalIgnoreCase).Select(relay => LineOf(relay, texts.Language))],
            query.Relay is not null ? chosen?.Fingerprint : open is not null && open.Code == country ? "" : null,
            open is not null && !isWhole);
    }

    /// <summary>How many the network has in each country. As long as Tor has never told it, the list in the program does.</summary>
    public static Dictionary<string, int> CountsOf(RelayList list, RelayEnd end) => list.IsEmpty
        ? BundledData.ExitCountries.ToDictionary(country => country.Code, country => end == RelayEnd.Exit ? country.Exits : country.Firsts, StringComparer.Ordinal)
        : Usable(list, end).CountBy(relay => relay.Country, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);

    private static IEnumerable<Relay> Usable(RelayList list, RelayEnd end) => list.All.Where(relay => end == RelayEnd.Exit ? relay.CanBeExit : relay.CanBeFirst);

    /// <summary>What was chosen can always be found and taken back, also a relay that has left the network (3.8.3).</summary>
    private static ImmutableArray<Choice> Always(string? lost, Texts texts)
    {
        var auto = new Choice("", texts["exit.auto"], texts["relays.autoHint"]);
        return lost is null ? [auto] : [auto, new Choice(lost, texts.Say("exit.oneRelay", HomeText.ShortFingerprint(lost)), texts["relays.notListed"])];
    }

    private static IEnumerable<CountryHit> CountriesOf(RelayQuery query, string? chosen, Language language)
    {
        var counts = CountsOf(query.List, query.End);
        if (chosen is not null) counts.TryAdd(chosen, 0);
        return counts.Where(country => query is { IsArtiHop: true, End: RelayEnd.First } ? country.Key == chosen : country.Value > 0 || country.Key == chosen)
            .Select(country => new CountryHit(country.Key, language.CountryName(country.Key), country.Value))
            .OrderBy(country => country.Name, language.Order);
    }

    private static bool IsMeant(Relay relay, string typed)
    {
        // Tor and other programs write the sign of the dollar in front, and some websites put blanks in between.
        var print = typed.Replace(" ", "", StringComparison.Ordinal).TrimStart('$');
        return relay.Name.Contains(typed, StringComparison.OrdinalIgnoreCase) || (print.Length >= ShortestPrint && relay.Fingerprint.StartsWith(print, StringComparison.OrdinalIgnoreCase));
    }

    private static RelayChoice LineOf(Relay relay, Language language) => new(relay.Fingerprint, relay.Name, language.Speed(relay.Speed), HomeText.ShortFingerprint(relay.Fingerprint));

    private sealed record CountryHit(string Code, string Name, int Count);
}

/// <summary>One relay in the list.</summary>
/// <param name="Value">The whole fingerprint.</param>
/// <param name="Text">Its name.</param>
/// <param name="Speed">As the network estimates it.</param>
/// <param name="Print">The start of the fingerprint.</param>
internal sealed record RelayChoice(object? Value, string Text, string Speed, string Print) : Choice(Value, Text, Hint: $"{Speed}, {Print}");
