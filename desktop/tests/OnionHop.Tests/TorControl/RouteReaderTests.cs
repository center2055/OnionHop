using OnionHop.Core.TorControl;

namespace OnionHop.Tests.TorControl;

/// <summary>The exit that is shown has to be the one that a browser gets now.</summary>
public sealed class RouteReaderTests
{
    private const string First = "$AAAA~guard", Middle = "$BBBB~middle", Exit = "$CCCC~exit", Other = "$DDDD~other";
    private const string Browser = "SOURCE_ADDR=127.0.0.1:4 PURPOSE=USER CLIENT_PROTOCOL=SOCKS5";
    private readonly RouteReader _reader = new();

    public RouteReaderTests() => Take(
        $"CIRC 1 BUILT {First},{Middle},{Exit} BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL",
        $"CIRC 2 BUILT {First},{Middle},{Other} PURPOSE=CONFLUX_LINKED");

    [Fact]
    public void The_relays_are_those_of_the_newest_page()
    {
        Take($"STREAM 5 NEW 0 one.example:443 {Browser}", "STREAM 5 SENTCONNECT 1 one.example:443");
        Assert.Empty(_reader.Relays);
        Take("STREAM 5 SUCCEEDED 1 one.example:443");
        Assert.Equal(["AAAA", "BBBB", "CCCC"], _reader.Relays);

        // Tor has taken another circuit, as it does every ten minutes.
        Take($"STREAM 6 NEW 0 two.example:80 {Browser}", "STREAM 6 SUCCEEDED 2 two.example:80");
        Assert.Equal(["AAAA", "BBBB", "DDDD"], _reader.Relays);

        // It stays also when all of it is closed.
        Take("STREAM 6 CLOSED 2 two.example:80 REASON=DONE", "CIRC 2 CLOSED", "STREAM 6 SUCCEEDED 1 two.example:80");
        Assert.Equal(["AAAA", "BBBB", "DDDD"], _reader.Relays);
    }

    /// <summary>The user takes a new route while a slow page still loads over the old one.</summary>
    [Fact]
    public void A_page_that_was_opened_earlier_and_comes_later_does_not_count()
    {
        Take(
            $"STREAM 5 NEW 0 slow.example:443 {Browser}", $"STREAM 6 NEW 0 quick.example:443 {Browser}",
            "STREAM 6 SUCCEEDED 2 quick.example:443", "STREAM 5 SUCCEEDED 1 slow.example:443");
        Assert.Equal("DDDD", _reader.Relays[^1]);
    }

    /// <summary>Tor gives the same relays to all who come without a login, and others to everybody else.</summary>
    [Theory]
    [InlineData("a program with relays of its own", "one.example:443", Browser + " SOCKS_USERNAME=\"app\" SOCKS_PASSWORD=\"17\"")]
    [InlineData("a phone that shares the connection", "one.example:443", "SOURCE_ADDR=192.168.1.30:4 PURPOSE=USER CLIENT_PROTOCOL=SOCKS5")]
    [InlineData("Tor itself", "192.0.2.4.$EEEE.exit:443", "SOURCE_ADDR=(Tor_internal):4 PURPOSE=DIR_FETCH")]
    [InlineData("mail, which many exits do not take", "mail.example:993", Browser)]
    [InlineData("an onion site, which has no exit", "abc.onion:443", Browser)]
    public void What_does_not_go_the_way_of_the_browser_is_not_looked_at(string what, string site, string words)
    {
        Take($"STREAM 5 NEW 0 {site} {words}", $"STREAM 5 SUCCEEDED 1 {site}");
        Assert.True(_reader.Relays.IsEmpty, what);
    }

    [Fact]
    public void A_circuit_that_Tor_has_not_told_about_gives_no_route()
    {
        Take($"STREAM 5 NEW 0 one.example:443 {Browser}", "STREAM 5 SUCCEEDED 9 one.example:443");
        Assert.Empty(_reader.Relays);
    }

    private void Take(params string[] events)
    {
        foreach (var text in events) _reader.Take(ControlWords.Read(text));
    }
}
