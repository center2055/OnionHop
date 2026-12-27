using OnionHop.App.Languages;

namespace OnionHop.App.Tests.Languages;

/// <summary>Numbers, times and countries, which every language writes in its own way.</summary>
public sealed class AmountsTests
{
    [Theory]
    [InlineData("en", 0, "0 MB")]
    [InlineData("en", 999, "0 kB")]
    [InlineData("en", 84_999, "84 kB")]
    [InlineData("en", 1_250_000, "1.2 MB")]
    [InlineData("de", 1_250_000, "1,2 MB")]
    [InlineData("en", 999_999_999, "999 MB")]
    [InlineData("en", 12_345_678_901, "12.3 GB")]
    public void Sizes_are_short(string language, long bytes, string expected) => Assert.Equal(expected, In(language).Language.Size(bytes).Replace('\u00A0', ' '));

    [Theory]
    [InlineData(0, "0 kB/s")]
    [InlineData(300, "0 kB/s")]
    [InlineData(1_250_000, "1.2 MB/s")]
    public void A_speed_of_nothing_keeps_the_unit_of_a_small_one(long bytes, string expected) => Assert.Equal(expected, In("en").Language.Speed(bytes).Replace('\u00A0', ' '));

    [Theory]
    [InlineData(59, "59 min")]
    [InlineData(61, "1 h 1 min")]
    [InlineData((26 * 60) + 5, "1 d 2 h")]
    public void Times_have_their_two_largest_units(int minutes, string expected) => Assert.Equal(expected, In("en").Lasts(TimeSpan.FromMinutes(minutes)).Replace('\u00A0', ' '));

    [Fact]
    public void Persian_has_its_own_digits_and_signs()
    {
        var persian = In("fa").Language;

        Assert.Equal(("۴۶٪", "۱:۰۵"), (persian.Percent(46), persian.Clock(TimeSpan.FromSeconds(65))));
        Assert.Contains("۱٫۲\u00A0MB", persian.Size(1_250_000), StringComparison.Ordinal);
    }

    /// <summary>Otherwise the signs at the ends of an address jump to the other side.</summary>
    [Fact]
    public void Latin_words_keep_their_direction_among_Persian_ones()
    {
        Assert.Contains("\u2068127.0.0.1:9050\u2069", In("fa").Say("protect.proxyHint", "127.0.0.1:9050"), StringComparison.Ordinal);
        Assert.Contains(" 127.0.0.1:9050 ", In("de").Say("protect.proxyHint", "127.0.0.1:9050"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "Germany")]
    [InlineData("de", "Deutschland")]
    [InlineData("fr", "Allemagne")]
    [InlineData("ru", "Германия")]
    [InlineData("zh", "德国")]
    [InlineData("fa", "آلمان")]
    [InlineData("azb", "Germany")]
    public void A_country_has_its_name_in_the_language(string language, string name) => Assert.Equal(name, In(language).Language.CountryName("de"));

    [Fact]
    public void No_country_is_without_a_name()
    {
        Assert.InRange(Countries.All.Count(), 245, 255);
        Assert.All(Language.All, language => Assert.All(Countries.All, code => Assert.True(language.CountryName(code).Length > 1, code)));
        Assert.Equal("??", Language.English.CountryName("??"));
    }

    private static Texts In(string language) => Texts.Of(Language.All.First(known => known.Code == language));
}
