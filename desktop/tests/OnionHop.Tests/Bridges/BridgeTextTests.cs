using System.Text.Json;
using OnionHop.Core.Bridges;

namespace OnionHop.Tests.Bridges;

public sealed class BridgeTextTests
{
    private static readonly SharedCases Cases = SharedCases.All;

    public static TheoryData<int> TextNumbers => SharedCases.Numbers(Cases.Texts.Length, atLeast: 49);

    [Theory]
    [MemberData(nameof(TextNumbers))]
    public void Reads_a_text_as_the_Android_app_does(int number)
    {
        var wanted = Cases.Texts[number];

        var checks = BridgeText.Read(wanted.Text);

        Assert.Equal(wanted.Results.Select(result => (result.Raw, result.Problem)), checks.Select(Told));
        Assert.Equal(wanted.Results.Select(result => result.Text), BridgeText.Split(wanted.Text).Select(line => line.Text));
        Assert.Equal(wanted.Bridges, BridgeList.Read(wanted.Text).Select(line => line.Raw));
    }

    [Fact]
    public void Finds_the_bridges_that_are_new()
    {
        var wanted = Cases.NewBridges;

        var fresh = BridgeList.Read(wanted.Text).Without(wanted.Known.Select(Sample.Line));

        Assert.NotEmpty(fresh);
        Assert.Equal(wanted.New, fresh.Select(line => line.Raw));
    }

    [Theory]
    [InlineData("1. {0}")]
    [InlineData("12) {0}")]
    [InlineData("     3\t{0}")]
    [InlineData("- {0}")]
    [InlineData("\u2022 {0}")]
    [InlineData("> {0}")]
    [InlineData(">> - {0}")]
    [InlineData("`{0}`")]
    [InlineData("**{0}**")]
    [InlineData("\"{0}\",")]
    [InlineData("\u201c{0}\u201d")]
    [InlineData("4: '{0}';")]
    [InlineData("\u25aa\ufe0f{0}")]
    [InlineData("Bridge: {0}")]
    [InlineData("bridge 2: {0}")]
    [InlineData("  \u200e{0}\u200f  ")]
    [InlineData("<li><code>{0}</code></li>")]
    [InlineData("<div class=\"line\">{0}<br/>")]
    public void Every_kind_is_found_behind_the_signs_of_a_list(string format)
    {
        foreach (var bridge in new[] { Sample.Obfs4(), Sample.WebTunnel(), Sample.Snowflake(), Sample.Meek(), Sample.Plain(), "[2001:db8::7]:443 " + Sample.Fingerprint })
        {
            var text = format.Replace("{0}", bridge, StringComparison.Ordinal);

            Assert.Equal((bridge, null), Told(Assert.Single(BridgeText.Read(text))));
        }
    }

    [Fact]
    public void A_mark_of_a_web_page_inside_a_line_does_not_tear_it() =>
        Assert.Equal((Sample.Obfs4(), null), Told(Assert.Single(BridgeText.Read($"<p><b>obfs4</b> {Sample.Obfs4()["obfs4 ".Length..].Replace(" cert", "</a> <wbr>cert", StringComparison.Ordinal)}</p>"))));

    [Theory]
    [InlineData("[26.12.25, 10:12:13] Jane Doe: {0}")]
    [InlineData("Jane Doe, [26.12.2025 10:12] {0}")]
    [InlineData("Try this one, it works for me: {0}")]
    [InlineData("10:12 Jane {0}")]
    [InlineData("Jane:{0}")]
    [InlineData("1.{0}")]
    [InlineData("-{0}")]
    [InlineData("\u7f51\u6865{0}")]
    public void A_bridge_with_a_kind_is_found_behind_the_words_of_a_chat(string format)
    {
        var text = format.Replace("{0}", Sample.Obfs4(), StringComparison.Ordinal);

        Assert.Equal((Sample.Obfs4(), null), Told(Assert.Single(BridgeText.Read(text))));
    }

    [Fact]
    public void Words_in_front_of_a_plain_address_can_say_that_it_is_something_else()
    {
        Assert.Equal(BridgeProblem.UnknownTransport, Told(Assert.Single(BridgeText.Read($"Exit {Sample.Plain()}"))).Problem);
        Assert.NotNull(Told(Assert.Single(BridgeText.Read($"This relay is down: {Sample.Plain()}"))).Problem);
        Assert.NotNull(Told(Assert.Single(BridgeText.Read($"x{Sample.Obfs4()}"))).Problem);
    }

    [Theory]
    [InlineData("1.")]
    [InlineData("1")]
    [InlineData("x=")]
    [InlineData("https://")]
    public void An_address_is_never_cut_out_of_something_longer(string front) =>
        Assert.NotNull(Told(Assert.Single(BridgeText.Read(front + Sample.Plain()))).Problem);

    /// <summary>An address that lost its end can still be a valid one, but of nobody or of somebody else.</summary>
    [Fact]
    public void The_end_of_a_line_is_never_cut_off()
    {
        var torn = $"- webtunnel 192.0.2.1:443 {Sample.Fingerprint} url=https://a.example/secret path ver=0.0.3";

        Assert.Equal((null, BridgeProblem.Argument), Told(Assert.Single(BridgeText.Read(torn))));
        Assert.Equal((null, BridgeProblem.Argument), Told(Assert.Single(BridgeText.Read($"Jane: {Sample.Obfs4()} thanks"))));
    }

    [Fact]
    public void A_line_is_never_cut_at_its_commas() // (3.13)
    {
        var snowflake = Sample.Snowflake();
        var webTunnel = $"webtunnel [2001:db8::1]:443 {Sample.Fingerprint} url=https://a.example/x,y ver=0.0.3";

        Assert.Equal([snowflake, webTunnel], BridgeList.Read($"{snowflake},\n{webTunnel}").Select(line => line.Raw));
    }

    [Fact]
    public void Each_line_keeps_its_own_kind() // (3.4.5, 3.7.6, 3.11.1)
    {
        var withoutName = Sample.Obfs4(3)["obfs4 ".Length..];

        var lines = BridgeList.Read($"{Sample.Snowflake()}\n{Sample.Plain()}\n{withoutName}\n{Sample.Obfs4(4)}");

        Assert.Equal([Transport.Snowflake, Transport.Plain, Transport.Obfs4, Transport.Obfs4], lines.Select(line => line.Transport));
        Assert.Equal(Sample.Plain(), lines[1].Raw);
        Assert.Equal(Sample.Obfs4(3), lines[2].Raw);
    }

    [Fact]
    public void The_kind_of_a_numbered_line_that_was_torn_is_not_lost_without_a_word() =>
        Assert.Equal([BridgeProblem.NotABridge, BridgeProblem.Argument], BridgeText.Read($"1. obfs4\n{Sample.Plain()}").Select(check => Told(check).Problem!.Value));

    [Fact]
    public void A_refused_line_is_named_by_its_number() // (#81)
    {
        var text = $"# mine\r\n\r\n{Sample.Obfs4()}\r\nobfs4 192.0.2.9 {Sample.Fingerprint}<br>Hello\r\nHello";

        Assert.Equal(
            [new BridgeCheck.Valid(Sample.Line(Sample.Obfs4())), new BridgeCheck.Invalid(4, BridgeProblem.Address, Transport.Obfs4), new BridgeCheck.Invalid(4, BridgeProblem.NotABridge), new BridgeCheck.Invalid(5, BridgeProblem.NotABridge)],
            BridgeText.Read(text));
    }

    [Fact]
    public void The_answer_of_Tors_bridge_service_is_read()
    {
        var answer = $$"""
            {
              "settings": [
                { "bridges": { "type": "obfs4", "source": "bridgedb", "bridge_strings": [
                  "{{Sample.Obfs4(1)}}",
                  "{{Sample.Obfs4(2).Replace("+", @"\u002B", StringComparison.Ordinal)}}",
                  "obfs4 example.org:443"
                ] } }
              ],
              "country": "xx",
              "note": "Bridge {{Sample.WebTunnel()}}"
            }
            """;

        Assert.Equal([(Sample.Obfs4(1), null), (Sample.Obfs4(2), null), (null, BridgeProblem.Address), (Sample.WebTunnel(), null)], BridgeText.Read(answer).Select(Told));
        Assert.Equal([4, 5, 6, 10], BridgeText.Split("\n" + answer).Select(line => line.Number - 1));
        Assert.Equal(4, BridgeText.Read(JsonSerializer.Serialize(JsonDocument.Parse(answer))).Length);
    }

    /// <summary>If each entry counted the lines from the beginning again, this would take many minutes on any computer.</summary>
    [Fact]
    public async Task A_big_text_is_read_in_a_moment()
    {
        var json = "[" + string.Join(",\n", Enumerable.Repeat($"\"{new string('x', 60)}\"", 400_000)) + "]";

        var lines = await Task.Run(() => BridgeText.Split(json), TestContext.Current.CancellationToken).InTimeAsync();

        Assert.Equal(400_000, lines[^1].Number);
    }

    /// <summary>Somebody who copies only a part of it still gets the bridges in that part.</summary>
    [Fact]
    public void A_piece_of_JSON_is_read_line_by_line() =>
        Assert.Equal([Sample.Obfs4(1), Sample.Snowflake()], BridgeList.Read($"\"bridges\": [\n    \"{Sample.Obfs4(1)}\",\n    \"{Sample.Snowflake()}\"\n  ],").Select(line => line.Raw));

    [Fact]
    public void JSON_cannot_carry_a_second_option_in_a_line()
    {
        var checks = BridgeText.Read($"[\"{Sample.Obfs4()}\\nSocksPort 0.0.0.0:9050\", \"{Sample.Obfs4()}\\u0000x\", \"\\ud800\"]");

        Assert.All(checks.OfType<BridgeCheck.Valid>(), check => Assert.Equal(Sample.Obfs4(), check.Line.Raw));
        Assert.NotEmpty(checks.OfType<BridgeCheck.Invalid>());
    }

    [Theory]
    [InlineData("&#xD800;")]
    [InlineData("&#1114112;")]
    [InlineData("&#0;")]
    public void A_number_that_is_no_sign_is_an_error_in_the_line_and_not_in_the_program(string sign) =>
        Assert.Equal((null, BridgeProblem.ForbiddenCharacter), Told(Assert.Single(BridgeText.Read(Sample.Obfs4() + sign))));

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"type\": \"obfs4\"}")]
    [InlineData("Hello")]
    public void A_text_without_a_bridge_gets_an_answer_too(string text) =>
        Assert.Equal((null, BridgeProblem.NotABridge), Told(Assert.Single(BridgeText.Read(text))));

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n\u200b\n# only a note")]
    public void Nothing_gives_nothing(string text) => Assert.Empty(BridgeText.Read(text));

    private static (string? Raw, BridgeProblem? Problem) Told(BridgeCheck check) => check switch
    {
        BridgeCheck.Valid valid => (valid.Line.Raw, null),
        BridgeCheck.Invalid invalid => (null, invalid.Problem),
        _ => throw new InvalidOperationException(),
    };
}
