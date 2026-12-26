using OnionHop.Core.TorControl;

namespace OnionHop.Tests.TorControl;

public sealed class ControlTextTests
{
    [Fact]
    public void An_answer_is_over_only_at_the_line_without_a_minus()
    {
        var reply = Single("250-version=0.4.9.18", "250-traffic/read=5", "250 OK");
        Assert.True(reply.IsOk);
        Assert.Equal("0.4.9.18", reply.Value("version"));
        Assert.Equal("5", reply.Value("traffic/read"));
        Assert.Null(reply.Value("traffic"));
    }

    /// <summary>3.x stopped at a line of the block that looked like the end, and read the rest as the next answer.</summary>
    [Fact]
    public void A_block_of_data_ends_only_at_its_dot()
    {
        var reply = Single("250+circuit-status=", "1 BUILT", "250 OK", "..hidden", "", ".", "250 OK");
        Assert.Equal("1 BUILT\n250 OK\n.hidden\n", reply.Value("circuit-status"));
        Assert.Equal(2, reply.Lines.Length);
    }

    [Fact]
    public void An_event_never_gets_into_an_answer()
    {
        var parser = new ControlReplyParser();
        Assert.Null(parser.Take("250-a=1"));
        Assert.Null(parser.Take("650-CONF_CHANGED"));
        Assert.Null(parser.Take("250-b=2"));
        var told = parser.Take("650 OK")!;
        Assert.True(told.IsEvent);
        Assert.Equal("CONF_CHANGED; OK", told.Text);
        var answer = parser.Take("250 OK")!;
        Assert.False(answer.IsEvent);
        Assert.Equal("a=1; b=2; OK", answer.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("250")]
    [InlineData("HTTP/1.1 400 Bad Request")]
    [InlineData("250*OK")]
    [InlineData("-50 OK")]
    public void What_is_not_a_reply_of_Tor_is_refused(string line) => Assert.Throws<FormatException>(() => new ControlReplyParser().Take(line));

    [Fact]
    public void The_code_is_that_of_the_last_line() => Assert.Equal(552, Single("250-a=1", "552 Unrecognized key \"b\"").Code);

    [Fact]
    public void Words_of_an_event_are_read_with_their_quotes()
    {
        var words = ControlWords.Read("""STREAM 6 NEW 0 example.org:443 SOURCE_ADDR=127.0.0.1:1 SOCKS_USERNAME="a \"b\" \\ \303\244 = c" LAST="" OPEN="x y""");
        Assert.Equal(["STREAM", "6", "NEW", "0", "example.org:443", "y"], words.Plain);
        Assert.Equal("a \"b\" \\ \u00e4 = c", words["SOCKS_USERNAME"]);
        Assert.Equal("", words["LAST"]);
        Assert.Equal("\"x", words["OPEN"]);
        Assert.Null(words["NEW"]);
    }

    [Theory]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a \"b\" \\c", "\"a \\\"b\\\" \\\\c\"")]
    [InlineData("J\u00e4ne\n", "\"J\\303\\244ne\\012\"")]
    public void Text_is_quoted_in_plain_ascii_and_read_back(string text, string quoted)
    {
        Assert.Equal(quoted, QuotedText.Write(text));
        var at = 0;
        Assert.True(QuotedText.TryRead(quoted + " more", ref at, out var back));
        Assert.Equal(text, back);
        Assert.Equal(quoted.Length, at);
    }

    /// <summary>FakeTor has its own reader for this form, checked against the output of a real "tor --hash-password".</summary>
    [Fact]
    public void Every_start_has_its_own_password()
    {
        var (one, other) = (new TorPassword(), new TorPassword());
        Assert.NotEqual(one.Text, other.Text);
        Assert.Matches("^[0-9A-F]{32}$", one.Text);
        Assert.Matches("^16:[0-9A-F]{16}60[0-9A-F]{40}$", one.Hash());
    }

    private static ControlReply Single(params string[] lines)
    {
        var parser = new ControlReplyParser();
        foreach (var line in lines[..^1]) Assert.Null(parser.Take(line));
        return parser.Take(lines[^1])!;
    }
}
