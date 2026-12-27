using System.Collections.Immutable;
using OnionHop.App.Controls;
using OnionHop.App.Languages;
using OnionHop.App.Relays;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Relays;

namespace OnionHop.App.Tests.Relays;

/// <summary>What stands in the two lists of the page Relays.</summary>
public sealed class RelayPicksTests
{
    private const string Lost = "AB0000000000000000000000000000000000000C";

    private static readonly RelayList Few = new(Homes.Noon,
    [
        Of("slow", "SE", 1, "1A2B3C4D", first: true), Of("quick", "SE", 9, "2A2B3C4D"), Of("guard", "SE", 5, "3A2B3C4D", exit: false, first: true), Of("swedenlover", "NL", 2, "4A2B3C4D"),
        Of("onlyfirst", "FI", 7, "5A2B3C4D", exit: false, first: true), Of("Quick", "DE", 3, "6A2B3C4D"),
    ]);

    [Fact]
    public void A_relay_that_is_no_exit_is_never_offered_as_one()
    {
        Assert.Equal(["", "DE", "NL", "SE"], Values(Pick().Countries));
        Assert.Equal(["", "quick", "slow"], Names(Pick(clicked: "SE").Relays));
        Assert.Empty(Pick(search: "guard").Countries);
        Assert.Empty(Pick(search: "3A2B3C4D").Countries);
        Assert.Equal(["", "guard", "slow"], Names(Pick(RelayEnd.First, clicked: "SE").Relays));
        Assert.Equal(["", "FI", "SE"], Values(Pick(RelayEnd.First).Countries));
    }

    [Fact]
    public void A_country_says_how_many_of_its_relays_can_be_chosen()
    {
        Assert.Equal([null, "1", "1", "2"], Pick().Countries.Select(line => line.Aside));
        Assert.Equal([null, "۱", "۱", "۲"], Pick(language: "fa").Countries.OrderBy(line => line.Aside, StringComparer.Ordinal).Select(line => line.Aside));
    }

    [Fact]
    public void The_fastest_relay_of_a_country_stands_first_with_its_speed_and_the_start_of_its_fingerprint()
    {
        var relay = Assert.IsType<RelayChoice>(Pick(clicked: "SE").Relays[1]);
        Assert.Equal(new RelayChoice(Few.All[1].Fingerprint, "quick", "9\u00A0MB/s", "2A2B3C4D"), relay);
        Assert.Equal("9\u00A0MB/s, 2A2B3C4D", relay.Hint);
    }

    [Fact]
    public void Automatic_stands_on_top_and_is_marked_as_long_as_nothing_is_chosen()
    {
        var picks = Pick();
        Assert.Equal(new Choice("", "Automatic", "Any country. Tor chooses."), picks.Countries[0]);
        Assert.Equal(("", null, null), (picks.Country, picks.Open, picks.Relay));
        Assert.Empty(picks.Relays);
    }

    [Fact]
    public void A_chosen_country_is_open_and_its_first_line_is_marked()
    {
        var picks = Pick(country: "SE");
        Assert.Equal(("SE", "SE", ""), (picks.Country, picks.Open, picks.Relay));
        Assert.Equal(new Choice("", "Any relay in Sweden", "Tor chooses one of them."), picks.Relays[0]);
    }

    [Fact]
    public void With_a_chosen_relay_its_country_is_marked_and_open_too()
    {
        var picks = Pick(relay: Few.All[1].Fingerprint, country: "DE");
        Assert.Equal(("SE", "SE", Few.All[1].Fingerprint), (picks.Country, picks.Open, picks.Relay));
    }

    /// <summary>It can have gone, or it is no exit any more. Then no list has it, and nobody would find what holds the connection up (3.8.3).</summary>
    [Theory]
    [InlineData(Lost)]
    [InlineData("3A2B3C4D00000000000000000000000000000000")]
    public void A_chosen_relay_that_is_not_in_the_list_can_still_be_found_and_taken_back(string relay)
    {
        var picks = Pick(relay: relay);
        Assert.Equal(["", relay], Values(picks.Countries)[..2]);
        Assert.Equal(new Choice(relay, $"Relay {relay[..8]}", "Your choice. It is not in this list."), picks.Countries[1]);
        Assert.Equal((relay, null, null), (picks.Country, picks.Open, picks.Relay));
        Assert.Null(Pick(relay: relay, clicked: "SE").Relay);
    }

    [Fact]
    public void A_chosen_country_without_any_relay_stays_in_the_list()
    {
        var picks = Pick(country: "AT");
        Assert.Contains(new Choice("AT", "Austria", Aside: "0"), picks.Countries);
        Assert.Equal([""], Values(picks.Relays));
    }

    [Theory]
    [InlineData("quick", "DE Quick, SE quick")]
    [InlineData("UICK", "DE Quick, SE quick")]
    [InlineData("4a2b", "NL swedenlover")]
    [InlineData("$4A2B 3C4D", "NL swedenlover")]
    [InlineData("4A2", "")]
    [InlineData("sweden", "NL swedenlover, SE quick slow")]
    [InlineData(" germany ", "DE Quick")]
    [InlineData("nothing like that", "")]
    public void The_search_finds_a_country_a_name_and_the_start_of_a_fingerprint(string search, string found)
    {
        var picks = Pick(search: search);
        Assert.Equal(found, string.Join(", ", Values(picks.Countries).Select(code => string.Join(' ', [code, .. Names(Pick(search: search, clicked: code).Relays).Skip(1)]))));
        Assert.Equal(Values(picks.Countries).FirstOrDefault(), picks.Open);
    }

    [Fact]
    public void A_country_that_the_search_does_not_have_is_not_open()
    {
        Assert.Equal("DE", Pick(search: "germany", clicked: "SE", country: "SE").Open);
        Assert.Equal("SE", Pick(search: "quick", clicked: "SE").Open);
    }

    [Fact]
    public void Enter_takes_the_relay_only_if_the_search_does_not_mean_its_country()
    {
        Assert.True(Pick(search: "quick").IsRelayHit);
        Assert.False(Pick(search: "germ").IsRelayHit);
        Assert.False(Pick(search: "nothing like that").IsRelayHit);
    }

    /// <summary>A new user in a country that blocks Tor has no list yet, but can choose where to come out.</summary>
    [Fact]
    public void Without_a_list_the_countries_come_from_the_program_and_no_relay_is_offered()
    {
        var picks = Pick(list: RelayList.None, clicked: "DE");
        Assert.Contains("DE", Values(picks.Countries));
        Assert.All(picks.Countries.Skip(1), line => Assert.NotEqual("0", line.Aside));
        Assert.Equal([""], Values(picks.Relays));
        Assert.True(Values(Pick(RelayEnd.First, list: RelayList.None).Countries).Length > picks.Countries.Length);
    }

    [Fact]
    public void ArtiHop_is_offered_countries_for_the_exit_and_nothing_else()
    {
        Assert.Equal([""], Values(Pick(isArtiHop: true, clicked: "SE").Relays));
        Assert.Equal(["", "DE", "NL", "SE"], Values(Pick(isArtiHop: true).Countries));
        Assert.Equal([""], Values(Pick(RelayEnd.First, isArtiHop: true).Countries));
        Assert.Equal(["", "SE"], Values(Pick(RelayEnd.First, country: "SE", isArtiHop: true).Countries));
    }

    private static RelayPicks Pick(
        RelayEnd end = RelayEnd.Exit, string? relay = null, string? country = null, string? clicked = null, string search = "", bool isArtiHop = false, RelayList? list = null, string language = "en") =>
        RelayPicks.Of(new RelayQuery(list ?? Few, end, relay, country, clicked, search, isArtiHop), Texts.Of(Language.All.First(known => known.Code == language)));

    private static Relay Of(string name, string country, int speed, string print, bool exit = true, bool first = false) => new(print + new string('0', 32), name, country, speed * 1_000_000L, exit, first);

    private static string[] Values(ImmutableArray<Choice> lines) => [.. lines.Select(line => (string)line.Value!)];

    private static string[] Names(ImmutableArray<Choice> lines) => [.. lines.Select(line => line is RelayChoice relay ? relay.Text : (string)line.Value!)];
}
