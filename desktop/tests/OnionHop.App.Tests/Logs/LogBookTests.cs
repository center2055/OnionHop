using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Logs;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Log;

namespace OnionHop.App.Tests.Logs;

public sealed class LogBookTests
{
    [Theory]
    [InlineData("Tor: Oct 03 14:03:02.000 [notice] Bootstrapped 5% (conn): Connecting to a relay", "Tor", "Normal", "Bootstrapped 5% (conn): Connecting to a relay")]
    [InlineData("Tor: Oct 03 14:03:02.000 [warn] Problem bootstrapping", "Tor", "Warning", "Problem bootstrapping")]
    [InlineData("Tor: [err] Reading config failed", "Tor", "Error", "Reading config failed")]
    [InlineData("Tor: Oct 03 14:03:02.000 [info] circuit_build_times(): Set timeout", "Tor", "Normal", "circuit_build_times(): Set timeout")]
    [InlineData("ArtiHop:  WARN artihop::tor_client: No answer", "ArtiHop", "Warning", "No answer")]
    [InlineData("ArtiHop: INFO artihop::tor_client: 10%: connecting", "ArtiHop", "Normal", "10%: connecting")]
    [InlineData("Bridge program: Connection was reset", "lyrebird", "Warning", "Connection was reset")]
    [InlineData("Tunnel program: +0100 2026-12-28 17:00:00 INFO [1234 0ms] inbound/tun[tun-in]: inbound connection to example.org:443", "sing-box", "Normal", "[1234 0ms] inbound/tun[tun-in]: inbound connection to example.org:443")]
    [InlineData("Tunnel program: +0100 2026-12-28 17:00:00 WARN network: no interface", "sing-box", "Warning", "network: no interface")]
    [InlineData("Tunnel program: FATAL[0000] start service: no adapter", "sing-box", "Error", "start service: no adapter")]
    [InlineData("The check of the tunnel got no page: IOException", "OnionHop", "Warning", "The check of the tunnel got no page: IOException")]
    [InlineData("The page for the check of the tunnel came on another way than through Tor", "OnionHop", "Warning", "The page for the check of the tunnel came on another way than through Tor")]
    [InlineData("Not undone: the adapter", "OnionHop", "Warning", "Not undone: the adapter")]
    [InlineData("Connected", "OnionHop", "Normal", "Connected")]
    [InlineData("Warning: Try 2, obfs4: stopped at 5% after 45 seconds", "OnionHop", "Warning", "Try 2, obfs4: stopped at 5% after 45 seconds")]
    [InlineData("Error: Could not connect: NothingAnswered", "OnionHop", "Error", "Could not connect: NothingAnswered")]
    [InlineData("The network settings could not be put back: denied", "OnionHop", "Warning", "The network settings could not be put back: denied")]
    [InlineData("Unexpected in the loop: IOException", "OnionHop", "Error", "Unexpected in the loop: IOException")]
    public void A_line_says_who_has_written_it_and_how_bad_it_is(string text, string source, string level, string message)
    {
        var line = LogLine.Of(1, Homes.Noon, text);
        Assert.Equal((source, level, message), (line.Source, $"{line.Level}", line.Message));
    }

    /// <summary>#81, #98: whoever writes a line can forget that others will read it.</summary>
    [Fact]
    public void Every_line_is_cleaned_before_anybody_can_see_it()
    {
        var book = Book();
        book.Add("Tor: [warn] No answer from 192.0.2.7:443 0123456789ABCDEF0123456789ABCDEF01234567");
        var line = book.After(0).Single();
        Assert.Equal((LogLevel.Warning, "No answer from [ip] [relay]"), (line.Level, line.Message));
    }

    [Fact]
    public void The_oldest_lines_go_when_there_are_too_many_and_the_newest_never()
    {
        var book = Book();
        for (var i = 1; i <= LogBook.Most + 1; i++) book.Add($"Line {i}");

        var all = book.After(0);
        Assert.Equal((LogBook.Most - 4_999, 5_001, LogBook.Most + 1), (all.Length, (int)book.Oldest, (int)all[^1].Number));
        Assert.Equal($"Line {LogBook.Most + 1}", all[^1].Message);
        Assert.Equal(["Line 50000", "Line 50001"], book.After(LogBook.Most - 1).Select(line => line.Message));
        Assert.Equal(200, book.Last().Count);
        Assert.EndsWith(" Line 50001", book.Last()[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Only_what_was_seen_is_cleared()
    {
        var book = Book();
        for (var i = 1; i <= 5; i++) book.Add($"Line {i}");
        book.Clear(3);
        Assert.Equal(["Line 4", "Line 5"], book.After(0).Select(line => line.Message));

        book.Clear(5);
        Assert.True(book.IsEmpty);
        book.Add("Line 6");
        Assert.Equal((6, 6), ((int)book.Oldest, (int)book.After(5).Single().Number));
    }

    private static LogBook Book() => new(new Redactor("/home/jane"), new FakeTimeProvider(Homes.Noon));
}
