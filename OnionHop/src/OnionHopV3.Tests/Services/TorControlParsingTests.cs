using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

public class TorControlParsingTests
{
    [Fact]
    public void ParseConnectedOrFingerprints_multiline_reply_returns_connected_only()
    {
        const string response = """
            250+orconn-status=
            $74FAD13168806246602538555B5521A0383A1875~mybridge CONNECTED
            $DA1ECF055635C1A6ED7F5B5F36296A5E3015CE57~other LAUNCHED
            $10A6CD36A537FCE513A322361547444B393989F0~third CONNECTED
            .
            250 OK
            """;

        var fingerprints = TorService.ParseConnectedOrFingerprints(response);

        Assert.Equal(2, fingerprints.Count);
        Assert.Contains("74FAD13168806246602538555B5521A0383A1875", fingerprints);
        Assert.Contains("10A6CD36A537FCE513A322361547444B393989F0", fingerprints);
        Assert.DoesNotContain("DA1ECF055635C1A6ED7F5B5F36296A5E3015CE57", fingerprints);
    }

    [Fact]
    public void ParseConnectedOrFingerprints_inline_single_connection_reply()
    {
        const string response = "250-orconn-status=$74fad13168806246602538555b5521a0383a1875~bridge CONNECTED\r\n250 OK";

        var fingerprints = TorService.ParseConnectedOrFingerprints(response);

        Assert.Single(fingerprints);
        // Normalized to uppercase so callers can match case-insensitively stored bridge fingerprints.
        Assert.Equal("74FAD13168806246602538555B5521A0383A1875", fingerprints[0]);
    }

    [Fact]
    public void ParseConnectedOrFingerprints_empty_or_garbage_returns_nothing()
    {
        Assert.Empty(TorService.ParseConnectedOrFingerprints("250 OK"));
        Assert.Empty(TorService.ParseConnectedOrFingerprints(""));
        Assert.Empty(TorService.ParseConnectedOrFingerprints("$notahex~x CONNECTED"));
    }

    private const string PinnedExit = "ABCDEF0123456789ABCDEF0123456789ABCDEF01";
    private const string ValidList = "250-consensus/valid-until=2026-12-24 15:00:00\r\n250 OK";
    private const string NotListedReply = $"552 Unrecognized key \"ns/id/{PinnedExit}\"";
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static string ListedReply(string flags) =>
        $"250+ns/id/{PinnedExit}=\r\n" +
        "r example q83vASNFZ4mrze8BI0VniavN7wE AAAAAAAAAAAAAAAAAAAAAAAAAAA 2026-12-24 08:00:00 192.0.2.10 443 0\r\n" +
        $"s {flags}\r\nw Bandwidth=1000\r\n.\r\n250 OK";

    [Theory]
    [InlineData("Exit Fast Running Valid", "Usable")]
    [InlineData("Fast Running Valid", "NotAnExit")]
    [InlineData("BadExit Exit Fast Running Valid", "NotAnExit")]
    public void A_pinned_exit_in_the_relay_list_is_judged_by_its_flags(string flags, string expected)
    {
        Assert.Equal(expected, TorService.ParsePinnedExitState(ValidList, ListedReply(flags), Now)?.ToString());
    }

    [Fact]
    public void A_pinned_exit_missing_from_a_valid_relay_list_is_not_listed()
    {
        Assert.Equal(TorService.PinnedExitState.NotListed, TorService.ParsePinnedExitState(ValidList, NotListedReply, Now));
    }

    [Theory]
    // An expired list from an earlier session: the relay may be back since.
    [InlineData("250-consensus/valid-until=2026-12-24 12:00:00\r\n250 OK", NotListedReply)]
    // No list yet.
    [InlineData("552 Unrecognized key \"consensus/valid-until\"", NotListedReply)]
    [InlineData("250-consensus/valid-until=\r\n250 OK", NotListedReply)]
    [InlineData("", NotListedReply)]
    [InlineData(ValidList, $"250-ns/id/{PinnedExit}=\r\n250 OK")]
    [InlineData(ValidList, "")]
    public void Without_a_clear_answer_nothing_is_said_about_the_pinned_exit(string validUntil, string relay)
    {
        Assert.Null(TorService.ParsePinnedExitState(validUntil, relay, Now));
    }
}
