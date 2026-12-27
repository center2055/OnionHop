using System.Globalization;
using OnionHop.App.Languages;

namespace OnionHop.App.Tests.Languages;

public sealed class TextsTests
{
    private static readonly Texts English = Texts.Parse(Language.English, """
        { "hello": "Hello", "relays": { "none": "No relays", "one": "{0} relay", "many": "{0} relays" }, "both": "{0} of {1}" }
        """, null);

    /// <summary>In 3.0.1 a text that was there twice stopped the app at the start.</summary>
    [Fact]
    public void A_text_that_is_there_twice_or_missing_never_stops_the_app()
    {
        var german = Texts.Parse(Of("de"), """{ "hello": "Hallo", "hello": "Guten Tag" }""", English);

        Assert.Equal("Guten Tag", german["hello"]);
        Assert.Equal("3 of 4", german.Say("both", 3, 4));
        Assert.Equal("nobody.knows", german["nobody.knows"]);
    }

    [Fact]
    public void What_comes_from_English_is_listed_too() =>
        Assert.Contains("both", Texts.Parse(Of("de"), """{ "hello": "Hallo" }""", English).Keys);

    [Theory]
    [InlineData(0, "No relays")]
    [InlineData(1, "1 relay")]
    [InlineData(2, "2 relays")]
    public void English_counts(int number, string text) => Assert.Equal(text, English.Count("relays", number));

    [Theory]
    [InlineData(1, "1 узел")]
    [InlineData(2, "2 узла")]
    [InlineData(5, "5 узлов")]
    [InlineData(11, "11 узлов")]
    [InlineData(12, "12 узлов")]
    [InlineData(21, "21 узел")]
    [InlineData(104, "104 узла")]
    [InlineData(0, "0 узлов")]
    public void Russian_has_three_forms(int number, string text)
    {
        var russian = Texts.Parse(Of("ru"), """{ "relays": { "one": "{0} узел", "few": "{0} узла", "many": "{0} узлов" } }""", English);

        Assert.Equal(text, russian.Count("relays", number));
    }

    [Theory]
    [InlineData("fr", 0, "one")]
    [InlineData("fr", 2, "many")]
    [InlineData("fa", 1, "one")]
    [InlineData("zh", 1, "many")]
    [InlineData("ckb", 1, "one")]
    [InlineData("azb", 7, "many")]
    [InlineData("de", 0, "many")]
    public void Every_language_has_its_own_rule(string code, int number, string form) => Assert.Equal(form, Of(code).FormFor(number));

    /// <summary>Half a sentence in one language and half in another helps nobody.</summary>
    [Fact]
    public void A_counted_text_that_is_missing_comes_from_English_with_its_forms_and_digits() =>
        Assert.Equal("1 relay", Texts.Parse(Of("fa"), "{ }", English).Count("relays", 1));

    [Fact]
    public void Numbers_have_the_digits_of_the_language()
    {
        var persian = Texts.Parse(Of("fa"), """{ "both": "{0} از {1}" }""", English);

        Assert.Equal("۱۲ از ۳۰", persian.Say("both", 12, 30));
        Assert.Equal("-٥", Of("ckb").Number(-5));
        Assert.Equal("1234567", Of("ru").Number(1234567));
    }

    [Theory]
    [InlineData("de", "en-US", "de")]
    [InlineData(null, "de-AT", "de")]
    [InlineData(null, "zh-Hant-TW", "zh")]
    [InlineData(null, "ku-Arab-IQ", "ckb")]
    [InlineData(null, "ku-TR", "en")]
    [InlineData(null, "az-Latn-AZ", "en")]
    [InlineData(null, "pt-BR", "en")]
    [InlineData("klingon", "de-DE", "en")]
    public void The_language_is_the_chosen_one_or_that_of_the_system(string? setting, string system, string code) =>
        Assert.Equal(code, Language.Of(setting, CultureInfo.GetCultureInfo(system)).Code);

    private static Language Of(string code) => Language.All.Single(language => language.Code == code);
}
