using System.Text.Json;
using OnionHop.Core.Bridges;
using OnionHop.Core.Planning;

namespace OnionHop.Tests.Planning;

public sealed class CountryTests
{
    private static readonly CountryTable Countries = PlanningSamples.Countries;

    [Fact]
    public void Knows_the_countries_that_censor()
    {
        Assert.Equal(31, Countries.Codes.Length);
        Assert.Equal((Risk.Severe, Risk.Restricted, Risk.Moderate, Risk.Unknown), (Countries.RiskOf("IR"), Countries.RiskOf("RU"), Countries.RiskOf("TR"), Countries.RiskOf("MO")));
        Assert.Equal([Transport.WebTunnel, Transport.Snowflake, Transport.Obfs4], Countries.OrderOf("CN"));
        Assert.Equal((Risk.Unknown, Risk.Unknown), (Countries.RiskOf("DE"), Countries.RiskOf(null)));
        Assert.Empty(Countries.OrderOf("DE"));
    }

    [Fact]
    public void A_damaged_table_is_not_taken_for_a_world_without_censors()
    {
        Assert.ThrowsAny<Exception>(() => CountryTable.Parse("[]x"));
        Assert.ThrowsAny<JsonException>(() => CountryTable.Parse("null"));
        Assert.ThrowsAny<Exception>(() => CountryTable.Parse("""[{"code":"IR","risk":"harmless","order":[],"timeZones":[],"windowsTimeZones":[]}]"""));
        Assert.ThrowsAny<Exception>(() => CountryTable.Parse("""[{"code":"IR","risk":"severe","order":["carrier pigeon"],"timeZones":[],"windowsTimeZones":[]}]"""));
        Assert.ThrowsAny<JsonException>(() => CountryTable.Parse("""[{"code":"IR","risk":"severe","order":[],"timeZones":[]}]"""));
    }

    /// <summary>A wrong letter in a name would only show in that country.</summary>
    [Fact]
    public void Every_country_is_found_by_its_time_zones_and_all_names_of_Windows_exist()
    {
        foreach (var country in JsonDocument.Parse(Bridges.Data.Read("countries.json")).RootElement.EnumerateArray())
        {
            var (zones, windowsZones) = (NamesIn("timeZones"), NamesIn("windowsTimeZones"));
            Assert.NotEmpty(zones);
            Assert.NotEmpty(windowsZones);
            Assert.All(zones.Concat(windowsZones), zone => Assert.Contains(country.GetProperty("code").GetString(), Countries.CountriesIn(zone)));
            Assert.All(windowsZones, zone => Assert.True(TimeZoneInfo.TryConvertWindowsIdToIanaId(zone, out _), zone));

            List<string> NamesIn(string property) => [.. country.GetProperty(property).EnumerateArray().Select(zone => zone.GetString()!)];
        }
    }

    [Theory] // From 3.13, all of them without asking anybody (3.9).
    [InlineData("Iran Standard Time", "en-US", "IR")]
    [InlineData("Asia/Tehran", "fa-IR", "IR")]
    [InlineData("asia/tehran", "en-US", "IR")]
    [InlineData("Europe/Moscow", "de-DE", "RU")]
    [InlineData("Russia Time Zone 11", "en-US", "RU")]
    [InlineData("China Standard Time", "zh-Hant-HK", "HK")]
    [InlineData("China Standard Time", "en-US", "CN")]
    [InlineData("West Asia Standard Time", "uz-Latn-UZ", "UZ")]
    [InlineData("West Asia Standard Time", "en-US", "TM")]
    [InlineData("W. Europe Standard Time", "de-DE", "DE")]
    [InlineData("W. Europe Standard Time", "fa-IR", "IR")]
    [InlineData("Europe/Berlin", "en", null)]
    [InlineData(null, "", null)]
    public void The_time_zone_and_the_language_tell_the_country(string? timeZone, string culture, string? country) =>
        Assert.Equal(country, Guess(null, null, timeZone, culture)?.Code);

    [Fact]
    public void What_the_user_says_counts_alone()
    {
        Assert.Equal(new CountryGuess("DE", CountrySource.Chosen), Guess("de", "IR", "Asia/Tehran", "fa-IR"));
        Assert.Equal(new CountryGuess("IR", CountrySource.TimeZone), Guess("Germany", null, "Asia/Tehran", "de-DE"));
    }

    [Fact]
    public void Of_all_other_signals_the_most_censored_country_counts()
    {
        Assert.Equal(new CountryGuess("CN", CountrySource.TimeZone), Guess(null, "DE", "Asia/Shanghai", "de-DE"));
        Assert.Equal(new CountryGuess("IR", CountrySource.Remembered), Guess(null, "IR", "Europe/Berlin", "de-DE"));
        Assert.Equal(new CountryGuess("RU", CountrySource.Language), Guess(null, "TR", "Europe/Berlin", "en-US", "ru-RU"));
    }

    [Fact]
    public void Of_two_that_are_equal_the_more_trusted_one_counts()
    {
        Assert.Equal(new CountryGuess("CN", CountrySource.Remembered), Guess(null, "CN", "Asia/Tehran", "fa-IR"));
        Assert.Equal(new CountryGuess("CN", CountrySource.TimeZone), Guess(null, null, "Asia/Shanghai", "fa-IR"));
        Assert.Equal(new CountryGuess("FR", CountrySource.Remembered), Guess(null, "FR", "Europe/Berlin", "de-DE"));
    }

    [Theory]
    [InlineData(" ir ", "IR")]
    [InlineData("\u0418\u0420", null)]
    [InlineData("I\u0307", null)]
    [InlineData("98", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_two_plain_letters_are_a_country(string? text, string? code) => Assert.Equal(code, CountryTable.CodeOf(text));

    private static CountryGuess? Guess(string? chosen, string? remembered, string? timeZone, params string[] cultures) =>
        CountryGuess.From(new CountrySignals(chosen, remembered, timeZone, [.. cultures]), Countries);
}
