using OnionHop.App.Bridges;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Tests.Bridges;

public sealed class RowTextTests
{
    private static readonly Texts English = Texts.Of(Language.All.First(language => language.Code == "en"));

    [Theory]
    [InlineData(null, "not tested")]
    [InlineData(false, "no answer")]
    [InlineData(true, "48 ms")]
    public void A_line_says_what_the_last_test_has_found(bool? hasWorked, string words) =>
        Assert.Equal(words, Plain(Row(BridgeSamples.Obfs4("192.0.2.11:443", 1), hasWorked).Ping));

    /// <summary>Only a large website in front of them has answered, and its time would make a slow bridge look fast.</summary>
    [Theory]
    [InlineData("snowflake")]
    [InlineData("meek")]
    public void The_time_of_a_front_is_not_shown_as_the_time_of_the_bridge(string kind)
    {
        var line = kind == "snowflake" ? BridgeSamples.Snowflake("example.net", 4) : $"meek_lite 192.0.2.20:80 {BridgeSamples.Fingerprint(5)} url=https://meek.example.org/ front=example.net";

        Assert.Equal("answers", Row(line, hasWorked: true).Ping);
    }

    [Theory]
    [InlineData(0, "today")]
    [InlineData(1, "yesterday")]
    [InlineData(12, "12 days ago")]
    [InlineData(-1, "today")]
    public void The_day_of_the_test_is_said_in_words(int days, string words) =>
        Assert.Equal(words, RowText.Of(Case(BridgeSamples.Obfs4("192.0.2.11:443", 1), true) with { DaysSinceTest = days }, English).Tested);

    [Theory]
    [InlineData("obfs4 192.0.2.77")]
    [InlineData("dnstt 192.0.2.4:80 0000000000000000000000000000000000000001 doh=https://dns.example.org/dns-query pubkey=0000000000000000000000000000000000000000000000000000000000000001 domain=t.example.org")]
    public void A_line_that_no_connection_can_use_says_so_and_stays(string line)
    {
        var row = Row(line, hasWorked: null);

        Assert.Equal(("cannot be used", false), (row.Ping, row.IsUsable));
        Assert.NotEqual("", row.Address);
    }

    [Theory]
    [InlineData("obfs4 192.0.2.11:443", "192.0.2.11:443")]
    [InlineData("webtunnel", "files.example.com")]
    [InlineData("snowflake", "example.net")]
    public void The_address_is_the_one_that_the_provider_would_see(string kind, string address)
    {
        var line = kind switch { "webtunnel" => BridgeSamples.WebTunnel(address, 3), "snowflake" => BridgeSamples.Snowflake(address, 4), _ => BridgeSamples.Obfs4(address, 1) };

        Assert.Equal(address, Row(line, hasWorked: null).Address);
    }

    [Fact]
    public void A_screen_reader_hears_all_of_a_line()
    {
        var bridge = new OwnBridge(BridgeSamples.WebTunnel("files.example.com", 3), IsOn: false, Name: "Spare", Test: new LastTest(Homes.Noon, Worked: true, 121));

        Assert.Equal("WebTunnel files.example.com, Spare, switched off, 121 ms, today", Plain(RowText.Of(new RowCase(bridge, false, false, false, 0), English).Name));
    }

    private static RowUi Row(string line, bool? hasWorked) => RowText.Of(Case(line, hasWorked), English);

    private static RowCase Case(string line, bool? hasWorked) =>
        new(new OwnBridge(line, Test: hasWorked is { } worked ? new LastTest(Homes.Noon, worked, worked ? 48 : null) : null), IsInUse: false, IsTesting: false, IsCopied: false, DaysSinceTest: 0);

    /// <summary>Without the signs that nobody sees.</summary>
    private static string Plain(string text) => text.Replace('\u00A0', ' ').Replace("\u2066", "", StringComparison.Ordinal).Replace("\u2069", "", StringComparison.Ordinal);
}
