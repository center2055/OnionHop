using OnionHopV3.Core;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Core;

/// <summary>Log lines that explain a connect which otherwise just times out.</summary>
public sealed class ConnectLogHintTests
{
    [Fact]
    public void A_small_bridge_list_where_nothing_answers_says_so()
    {
        var message = OnionHopClient.DescribeSmallBridgeListCheck(total: 3, responded: 0);

        Assert.Contains("none of your 3 bridges responded", message);
        Assert.Contains("trying them anyway", message);
        Assert.Contains("@GetBridgesBot", message);
    }

    [Fact]
    public void A_single_bridge_reads_as_one()
    {
        Assert.Contains("your bridge did not respond", OnionHopClient.DescribeSmallBridgeListCheck(total: 1, responded: 0));
        Assert.Equal("Bridge check: 1 of 1 bridge responded.", OnionHopClient.DescribeSmallBridgeListCheck(total: 1, responded: 1));
    }

    [Fact]
    public void Answering_bridges_are_counted()
    {
        Assert.Equal("Bridge check: 2 of 3 bridges responded.", OnionHopClient.DescribeSmallBridgeListCheck(total: 3, responded: 2));
    }

    [Theory]
    [InlineData("snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://1098762253.rsc.cdn77.org/", true)]
    [InlineData("meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net", true)]
    [InlineData("webtunnel [2001:db8::1]:443 A143C79FF77B4354E98907944F8B1966C30DBC58 url=https://example.org/path", false)]
    [InlineData("obfs4 5.199.162.203:4433 A143C79FF77B4354E98907944F8B1966C30DBC58 cert=abc iat-mode=0", false)]
    public void Only_bridges_of_their_own_are_probed_in_a_small_list(string line, bool brokerOnly)
    {
        Assert.Equal(brokerOnly, BridgeScanService.IsBrokerTransportLine(line));
    }

    [Fact]
    public void A_pinned_strict_exit_relay_is_named_with_what_it_does()
    {
        var message = OnionHopClient.DescribePinnedExitRelay("$ABCDEF0123456789ABCDEF0123456789ABCDEF01", strict: true);

        Assert.Contains("$ABCDEF0123456789ABCDEF0123456789ABCDEF01", message);
        Assert.Contains("Manual Exit Node Fingerprint", message);
        Assert.Contains("exit location on Home does not apply", message);
        Assert.Contains("nothing connects", message);
    }

    [Fact]
    public void A_pinned_exit_relay_without_strict_mode_falls_back()
    {
        var message = OnionHopClient.DescribePinnedExitRelay("ABCDEF0123456789ABCDEF0123456789ABCDEF01", strict: false);

        Assert.Contains("Tor uses another one", message);
        Assert.DoesNotContain("nothing connects", message);
    }

    [Fact]
    public void The_direct_ip_is_masked_like_the_other_log_lines()
    {
        // #98: "Smart Connect: detected direct IP" printed the whole address into a public issue.
        Assert.Equal("151.238.x.x", OnionHopClient.MaskIpForLog("151.238.121.190"));
    }
}
