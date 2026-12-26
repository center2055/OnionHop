using OnionHop.Core.Connecting;
using OnionHop.Core.TorControl;

namespace OnionHop.Tests.TorControl;

public sealed class TorMessagesTests
{
    [Theory]
    [InlineData("Could not bind to 127.0.0.1:9050: Address already in use [WSAEADDRINUSE ]. Is Tor already running?", ReasonCode.PortBusy)]
    [InlineData("Could not bind to 192.0.2.4:9050: Cannot assign requested address", ReasonCode.ShareAddressGone)]
    [InlineData("Managed proxy at 'pluggable_transports/lyrebird' failed at launch.", ReasonCode.TransportDidNotStart)]
    [InlineData("Managed proxy \"pluggable_transports/lyrebird\" having PID 12 terminated with status code 2", ReasonCode.TransportDidNotStart)]
    [InlineData("Managed proxy failed to configure the pluggable transport's outgoing proxy. (proxy test failure:EOF)", ReasonCode.UpstreamProxyFailed)]
    [InlineData("Client managed proxy encountered a method error. (meek_lite no such transport)", ReasonCode.TransportDidNotStart)]
    [InlineData("Our clock is 3 hours behind the time published in the consensus network status document", ReasonCode.ClockWrong)]
    [InlineData("Received NETINFO cell with skewed time: It seems that our clock is ahead by 3 days", ReasonCode.ClockWrong)]
    [InlineData("Socks5Proxy failed to parse or resolve. Please fix.", ReasonCode.UpstreamProxyFailed)]
    [InlineData("Failed to parse/validate config: You cannot set both UseBridges and EntryNodes.", ReasonCode.ConfigRefused)]
    // Both are there every time the network is switched off and on again.
    [InlineData("Managed proxy \"N/A\" having PID 12 terminated with status code 0", null)]
    [InlineData("We were supposed to connect to bridge '[hidden]:443' using pluggable transport 'obfs4', but we can't find a pluggable transport proxy supporting 'obfs4'.", null)]
    [InlineData("Tried for 120 seconds to get a connection to [scrubbed]:443. Giving up.", null)]
    [InlineData("Problem bootstrapping. Stuck at 2% (conn_done_pt): Connected to pluggable transport. (DONE; DONE; count 1)", null)]
    public void Words_of_Tor_have_a_meaning(string line, ReasonCode? code) => Assert.Equal(code, TorMessages.ProblemIn(line, withBridges: true));

    /// <summary>One that breaks down later is started again by Tor itself.</summary>
    [Theory]
    [InlineData("Managed proxy failed to configure the pluggable transport's outgoing proxy. (proxy test failure:EOF)", true)]
    [InlineData("Managed proxy at 'pluggable_transports/lyrebird' failed at launch.", true)]
    [InlineData("Managed proxy \"pluggable_transports/lyrebird\" having PID 12 terminated with status code 1", false)]
    public void Tor_does_not_go_on_without_a_bridge_program_that_never_worked(string line, bool gone) => Assert.Equal(gone, TorMessages.SaysThatBridgeProgramIsGone(line));

    /// <summary>With bridges this is said about every single one that is dead, while others work (#44).</summary>
    [Theory]
    [InlineData("Proxy Client: unable to connect OR connection (handshaking (proxy)) with 192.0.2.1:443 (\"general SOCKS server failure\")")]
    [InlineData("The connection to the SOCKS5 proxy server at 192.0.2.1:1080 just failed. Make sure that the proxy server is up and running.")]
    [InlineData("The https proxy sent back an unexpected status code 407 (\"Proxy Authentication Required\"). Closing.")]
    public void A_proxy_that_fails_is_a_reason_only_without_bridges_44(string line)
    {
        Assert.Equal(ReasonCode.UpstreamProxyFailed, TorMessages.ProblemIn(line, withBridges: false));
        Assert.Null(TorMessages.ProblemIn(line, withBridges: true));
    }

    [Theory]
    [InlineData("STATUS_CLIENT NOTICE BOOTSTRAP PROGRESS=100 TAG=done SUMMARY=\"Done\"", 100, null)]
    [InlineData("STATUS_CLIENT WARN BOOTSTRAP PROGRESS=1 TAG=conn_pt SUMMARY=\"x\" WARNING=\"Can't connect to bridge\" REASON=PT_MISSING COUNT=1", 1, ReasonCode.TransportDidNotStart)]
    [InlineData("STATUS_CLIENT WARN BOOTSTRAP PROGRESS=14 TAG=handshake SUMMARY=\"x\" WARNING=\"Clock skew\" REASON=CLOCK_SKEW COUNT=1", 14, ReasonCode.ClockWrong)]
    // Dead bridges and not a broken bridge program, as 3.x said (#89).
    [InlineData("STATUS_CLIENT WARN BOOTSTRAP PROGRESS=2 TAG=conn_done_pt SUMMARY=\"x\" WARNING=\"DONE\" REASON=DONE COUNT=3", 2, null)]
    public void Reports_about_the_start_are_read(string text, int percent, ReasonCode? problem)
    {
        var report = TorMessages.Bootstrap(ControlWords.Read(text))!;
        Assert.Equal(percent, report.Percent);
        Assert.Equal(problem, report.Problem?.Code);
    }

    [Fact]
    public void Other_events_are_no_report() => Assert.Null(TorMessages.Bootstrap(ControlWords.Read("STATUS_CLIENT NOTICE CIRCUIT_ESTABLISHED")));

    [Fact]
    public void The_first_complaint_says_why_Tor_has_ended()
    {
        var reason = TorMessages.WhyEnded(
            ["[notice] Opening Socks listener on 127.0.0.1:9050", "[warn] our clock is wrong", "[warn] Could not bind to 127.0.0.1:9050: Address already in use.", "[err] Reading config failed--see warnings above."], 1);
        Assert.Equal(ReasonCode.PortBusy, reason.Code);
        Assert.Contains("Could not bind", reason.Detail, StringComparison.Ordinal);

        Assert.Equal(new Reason(ReasonCode.EngineStopped, "It ended with code 3. [err] Bug!"), TorMessages.WhyEnded(["[notice] a", "[err] Bug!", "[notice] b"], 3));
        Assert.Equal(new Reason(ReasonCode.EngineStopped, "It ended with code -9"), TorMessages.WhyEnded([], -9));
    }
}
