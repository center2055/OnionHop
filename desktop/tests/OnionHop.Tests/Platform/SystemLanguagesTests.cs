using OnionHop.Core.Bridges.Supply;
using OnionHop.Core.Planning;
using OnionHop.Platform;

namespace OnionHop.Tests.Platform;

/// <summary>
/// The command line knows no languages by itself, because it also runs where libicu is missing (#89). Without them it would
/// go to the open Tor network first in a country that blocks it.
/// </summary>
public sealed class SystemLanguagesTests
{
    [Theory]
    [InlineData("fa_IR.UTF-8", "fa_IR")]
    [InlineData("de_AT@euro", "de_AT")]
    [InlineData("zh-Hans-CN", "zh-Hans-CN")]
    public void The_name_stays_and_the_letters_of_the_file_system_go(string value, string name) => Assert.Equal([name], SystemLanguages.Of([value, null, ""]));

    /// <summary>Scripts set LC_ALL to C, so that programs speak English.</summary>
    [Fact]
    public void A_language_that_a_script_has_set_does_not_hide_the_other_one()
    {
        var languages = SystemLanguages.Of(["C.UTF-8", "fa_IR.UTF-8", "fa_IR"]);
        Assert.Equal(["C", "fa_IR"], languages);
        Assert.Equal("IR", CountryGuess.From(new CountrySignals(null, null, null, languages), BundledData.Countries)?.Code);
    }

    /// <summary>On Linux nobody has to have set one.</summary>
    [Fact]
    public void This_computer_can_be_asked() =>
        Assert.All(SystemLanguages.Read(), language => Assert.Matches("^[A-Za-z][A-Za-z0-9_-]*$", language));

    [Fact]
    public void Windows_always_has_one()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these.");
        Assert.NotEmpty(SystemLanguages.Read());
    }
}
