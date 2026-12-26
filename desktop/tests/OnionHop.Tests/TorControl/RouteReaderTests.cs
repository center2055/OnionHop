using OnionHop.Core.TorControl;

namespace OnionHop.Tests.TorControl;

public sealed class RouteReaderTests
{
    private const string First = "$AAAA~guard", Middle = "$BBBB~middle", Exit = "$CCCC~exit";
    private readonly RouteReader _reader = new();

    [Fact]
    public void The_relays_are_those_of_our_own_check()
    {
        Take($"CIRC 1 BUILT {First},{Middle},{Exit} BUILD_FLAGS=NEED_CAPACITY PURPOSE=GENERAL",
            $"CIRC 2 BUILT {First},{Middle},$DDDD~other PURPOSE=CONFLUX_LINKED",
            "STREAM 5 NEW 0 example.org:443 SOURCE_ADDR=127.0.0.1:4 PURPOSE=USER SOCKS_USERNAME=\"onionhop-check\" SOCKS_PASSWORD=\"17\"",
            "STREAM 6 NEW 0 private.example:443 SOURCE_ADDR=127.0.0.1:5 PURPOSE=USER SOCKS_USERNAME=\"browser\"",
            "STREAM 6 SUCCEEDED 1 private.example:443");
        Assert.Empty(_reader.Relays);

        Take("STREAM 5 SENTCONNECT 2 example.org:443", "STREAM 5 SUCCEEDED 2 example.org:443");
        Assert.Equal(["AAAA", "BBBB", "DDDD"], _reader.Relays);

        // It stays the route of the last check, also when all of it is closed.
        Take("STREAM 5 CLOSED 2 example.org:443 REASON=DONE", "CIRC 2 CLOSED", "STREAM 5 SUCCEEDED 1 private.example:443");
        Assert.Equal(["AAAA", "BBBB", "DDDD"], _reader.Relays);
    }

    [Fact]
    public void A_circuit_that_Tor_has_not_told_about_gives_no_route()
    {
        Take("STREAM 5 NEW 0 example.org:443 SOCKS_USERNAME=\"onionhop-check\"", "STREAM 5 SUCCEEDED 9 example.org:443");
        Assert.Empty(_reader.Relays);
    }

    private void Take(params string[] events)
    {
        foreach (var text in events) _reader.Take(ControlWords.Read(text));
    }
}
