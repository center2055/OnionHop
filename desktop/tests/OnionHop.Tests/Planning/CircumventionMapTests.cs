using System.Text.Json;
using OnionHop.Core.Bridges;
using OnionHop.Core.Planning;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Planning;

public sealed class CircumventionMapTests
{
    private static readonly DateTimeOffset Now = PlanningSamples.Now;

    [Theory]
    [InlineData("BY", "Snowflake WebTunnel")]
    [InlineData("CN", "WebTunnel Snowflake Obfs4")]
    [InlineData("EG", "Obfs4 Snowflake")]
    [InlineData("HK", "Obfs4 Snowflake")]
    [InlineData("IR", "WebTunnel Snowflake Obfs4")]
    [InlineData("MM", "WebTunnel Obfs4 Snowflake")]
    [InlineData("RU", "Snowflake WebTunnel Obfs4")]
    [InlineData("TM", "Snowflake Obfs4 Meek")]
    [InlineData("DE", "")]
    [InlineData(null, "")]
    public void Reads_Tors_order_for_each_country(string? country, string kinds) =>
        Assert.Equal(kinds, string.Join(' ', PlanningSamples.TorsMap.For(country).Select(advice => advice.Transport)));

    [Fact]
    public void Tors_lines_stay_as_they_are() // (3.9)
    {
        var file = JsonDocument.Parse(Data.Read("circumvention-map.json")).RootElement;

        foreach (var country in file.EnumerateObject())
        {
            var written = country.Value.GetProperty("settings").EnumerateArray()
                .Select(setting => setting.GetProperty("bridges"))
                .Where(bridges => bridges.TryGetProperty("bridge_strings", out _))
                .SelectMany(bridges => bridges.GetProperty("bridge_strings").EnumerateArray().Select(line => string.Join(' ', line.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries))));

            Assert.Equal(written.Distinct().Order(), PlanningSamples.TorsMap.For(country.Name.ToUpperInvariant()).SelectMany(advice => advice.Lines).Select(line => line.Raw).Order());
        }

        Assert.NotEmpty(PlanningSamples.TorsMap.For("RU")[0].Lines);
    }

    [Fact]
    public void Kinds_that_this_version_does_not_have_and_wrong_lines_are_left_out()
    {
        var map = CircumventionMap.Parse($$$"""
            {
              "aa": {"settings": [
                {"bridges": {"type": "conjure", "source": "builtin"}},
                {"bridges": {"type": "meek", "source": "builtin", "bridge_strings": ["{{{Sample.Meek(1)}}}", "{{{Sample.Obfs4(1)}}}", "nothing"]}},
                {"bridges": {"type": "obfs4", "source": "bridgedb"}},
                {"bridges": {"type": "meek-azure", "source": "builtin", "bridge_strings": ["{{{Sample.Meek(2)}}}", "{{{Sample.Meek(1)}}}"]}}
              ]},
              "bb": {"settings": [{"bridges": {"type": "conjure", "source": "builtin"}}]},
              "cc": {}, "dd": {"settings": [null]}
            }
            """, Now)!;

        Assert.Equal(["AA"], map.Codes);
        Assert.Equal([Transport.Meek, Transport.Obfs4], map.For("AA").Select(advice => advice.Transport));
        Assert.Equal([Sample.Meek(1), Sample.Meek(2)], map.For("AA")[0].Lines.Select(line => line.Raw));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("<html>blocked</html>")]
    [InlineData("[]")]
    [InlineData("""{"ir":{"settings":[{"bridges":{"type":null}}]}}""")]
    [InlineData("""{"ir":{"settings":[{"bridges":{"source":"builtin"}}]}}""")]
    [InlineData("""{"ir":{"settings":[]}}""")]
    [InlineData("""{"ir":{"settings":[{"bridges":{"type":"obfs4"}}]},"IR":{"settings":[{"bridges":{"type":"obfs4"}}]}}""")]
    [InlineData("""{"ir":{"settings":[{"bridges":{"type":"\ud800"}}]}}""")]
    [InlineData("""{"\ud800":{"settings":[{"bridges":{"type":"obfs4"}}]}}""")]
    public void A_damaged_or_empty_map_is_no_map(string json) => Assert.Null(CircumventionMap.Parse(json, Now));

    [Fact]
    public void Of_the_saved_and_the_bundled_advice_the_newer_one_counts() // (3.13)
    {
        var bundled = PlanningSamples.TorsMap;
        var older = CircumventionMap.Parse(Data.Read("circumvention-map.json"), Now.AddDays(-1));
        var newer = CircumventionMap.Parse(Data.Read("circumvention-map.json"), Now.AddDays(1));

        Assert.Same(bundled, CircumventionMap.Newer(bundled, null));
        Assert.Same(bundled, CircumventionMap.Newer(bundled, older));
        Assert.Same(newer, CircumventionMap.Newer(bundled, newer));
    }
}
