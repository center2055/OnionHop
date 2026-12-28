using System.Collections.Immutable;
using OnionHop.App.Languages;
using OnionHop.App.Settings;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Settings;

/// <summary>"Search all settings". People type the name that they know, from the help, from 3.x or their own word for it.</summary>
public sealed class SettingsSearchTests
{
    public static TheoryData<string> Languages => [.. Language.All.Select(language => language.Code)];

    [Theory]
    [MemberData(nameof(Languages))]
    public void Every_row_is_found_by_its_title(string language)
    {
        var texts = TextsOf(language);

        Assert.All(SettingsTable.Rows, row => Assert.True(Find(texts[row.Title], language).Rows.Contains(Seen(row)), $"{row.Id}"));
    }

    /// <summary>All names of OnionHop 3 in all of its languages, and all plain words, in an app that speaks another language than most of them.</summary>
    [Fact]
    public void Every_other_name_finds_its_setting_or_what_became_of_it()
    {
        var shown = Shown("fa");

        Assert.True(SettingNames.All.Length > 80, "A test that looks at nothing is always green.");
        Assert.All(SettingNames.All, name => Assert.All(name.Names.Where(word => word.Length > 0), word => Assert.True(Finds(name, word, shown), $"{name.Key}: {word}")));
    }

    [Theory]
    [InlineData("kill", RowId.Block)]
    [InlineData("KILL-switch", RowId.Block)]
    [InlineData("  9050 Port ", RowId.SocksPort)]
    [InlineData("Notaus", RowId.Block)]
    [InlineData("ipv6 tunnel", RowId.TunnelIpv6)]
    [InlineData("SNI", RowId.Fronts)]
    [InlineData("mtu", RowId.TunnelMtu)]
    [InlineData("only tor", RowId.TorOnly)]
    [InlineData("hybrid mode", RowId.AppRules)]
    [InlineData("block these countries", RowId.SiteRules)]
    [InlineData("whonix", null)]
    internal void Words_can_be_written_in_any_way(string typed, RowId? found)
    {
        var hits = Find(typed);

        Assert.Equal(found is not null, hits.Rows.Contains(found ?? RowId.Block));
        Assert.Equal(found is null, hits.Rows.Count == 0);
    }

    /// <summary>3.8.3: a switch that changes the traffic could not be found. Here also those that have no effect now.</summary>
    [Fact]
    public void A_setting_without_effect_is_found_too()
    {
        var hits = Find("kill switch");

        Assert.Equal([RowId.Block], hits.Rows);
        Assert.NotNull(Shown("en")[RowId.Block].WhyNot);
    }

    [Theory]
    [InlineData("dns", "DNS leak protection", "Not a switch any more.")]
    [InlineData("run as a snowflake", "Run as a Snowflake proxy", "This version of OnionHop cannot do it yet.")]
    [InlineData("xray", "xray", "Gone.")]
    public void What_is_gone_or_comes_later_says_so(string typed, string title, string text)
    {
        var other = Find(typed).Others.First();

        Assert.StartsWith(title, other.Title, StringComparison.Ordinal);
        Assert.StartsWith(text, other.Text, StringComparison.Ordinal);
    }

    /// <summary>With the first letter the page would be full of what is not there.</summary>
    [Fact]
    public void What_is_gone_needs_three_letters()
    {
        Assert.Empty(Find("dn").Others);
        Assert.NotEmpty(Find("dns").Others);
    }

    /// <summary>The fields of the proxy are only there with a proxy. Then the row that opens them has to be the hit.</summary>
    [Fact]
    public void What_is_not_there_now_leads_to_the_row_that_brings_it()
    {
        var with = AppSettings.New(SystemKind.Windows).With(SettingsRegistry.UpstreamType, UpstreamProxyType.Socks5).With(SettingsRegistry.UpstreamAddress, new ProxyAddress("proxy.example", 1080));

        Assert.Equal([RowId.UpstreamType], Find("password").Rows.Where(IsOfTheProxy));
        Assert.Equal([RowId.UpstreamType, RowId.UpstreamUser, RowId.UpstreamPassword], Find("password", settings: with).Rows.Where(IsOfTheProxy).Order());

        static bool IsOfTheProxy(RowId id) => SettingsTable.Rows.First(row => row.Id == id).Group == SettingsGroup.Proxy;
    }

    private static Texts TextsOf(string language) => Texts.Of(Language.All.First(known => known.Code == language));

    private static SearchHits Find(string typed, string language = "en", AppSettings? settings = null) => SettingsSearch.Find(typed, Shown(language, settings), TextsOf(language));

    private static Dictionary<RowId, RowUi> Shown(string language, AppSettings? settings = null) =>
        SettingsTable.Rows.ToDictionary(row => row.Id, row => SettingsText.Of(row, settings ?? AppSettings.New(SystemKind.Windows), new SettingsFacts(SystemKind.Windows, UpdateChannel.Stable), TextsOf(language)));

    /// <summary>A row of a proxy that nobody has chosen is not there.</summary>
    private static RowId Seen(SettingsRow row, Dictionary<RowId, RowUi>? shown = null) => (shown ?? Shown("en"))[row.Id].IsThere ? row.Id : row.Under!.Value;

    private static bool Finds(SettingNames name, string word, Dictionary<RowId, RowUi> shown)
    {
        var texts = TextsOf("fa");
        var hits = SettingsSearch.Find(word, shown, texts);
        var rows = SettingsTable.Rows.Where(row => (row.Setting?.Key ?? $"{row.Id}") == name.Key).ToImmutableArray();
        if (!rows.IsEmpty) return rows.All(row => hits.Rows.Contains(Seen(row, shown)));

        // Several switches of 3.x can have become one thing, which is said once.
        var titles = SettingNames.All.Where(other => other.Key == name.Key).Select(other => other.In(texts.Language));
        return hits.Others.Count(other => titles.Contains(other.Title)) == 1;
    }
}
