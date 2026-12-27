using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Net;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.FakeTorTests;
using OnionHop.Tests.Tunnel;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Covering;

/// <summary>"Yes" and "no" only when it is certain.</summary>
public sealed class TunnelProofTests
{
    private const string Page = "<title>Tor Project | Anonymity Online</title>";

    private static readonly RoutingPlan Plan = Plans.Full with { Check = new TunnelCheck("check.example", 443, "c4D5") };

    private readonly FastClock _time = new();
    private readonly List<string> _log = [];
    private int _tries;

    [Fact]
    public async Task A_page_through_the_tunnel_is_a_yes_and_it_is_asked_for_as_any_program_does_it()
    {
        WebWay? way = null;
        Uri? address = null;
        var answer = await RunAsync((by, question) =>
        {
            (way, address) = (by, question.Address);
            return Page;
        });

        Assert.Equal((TunnelCarrying.Yes, 1), (answer, _tries));
        Assert.Equal("https://check.example/", address!.AbsoluteUri);
        var isMadeUp = Assert.IsType<WebWay.IntoTunnel>(way).IsMadeUp;
        Assert.Equal((false, true, false), (isMadeUp(IPAddress.Parse("192.0.2.7")), isMadeUp(IPAddress.Parse("198.18.200.1")), isMadeUp(IPAddress.Parse("198.18.99.1"))));
    }

    /// <summary>Tor needs a moment after a start, and a site can be slow.</summary>
    [Fact]
    public async Task One_page_that_does_not_come_is_not_the_end()
    {
        Assert.Equal(TunnelCarrying.Yes, await RunAsync((_, _) => _tries < 3 ? throw new WebFailure("It took too long") : Page));
        Assert.Equal(3, _tries);
        Assert.Equal(2, _log.Count);
    }

    /// <summary>If the request has arrived in Tor, the tunnel does carry, and the site or its relays can be the reason.</summary>
    [Theory]
    [InlineData(0, 0, TunnelCarrying.No)]
    [InlineData(4, 4, TunnelCarrying.No)]
    [InlineData(4, 5, TunnelCarrying.NotSure)]
    [InlineData(null, null, TunnelCarrying.No)]
    public async Task Without_a_page_Tor_is_asked_whether_the_request_has_arrived(int? before, int? after, TunnelCarrying expected)
    {
        var tor = new FakeTorSession(new CallLog(), () => Task.CompletedTask, () => { }) { OnCount = login => login != "c4D5" ? null : _tries == 0 ? before : after };
        Assert.Equal(expected, await RunAsync((_, _) => throw new WebFailure("It took too long"), tor));
        Assert.Equal(3, _tries);
    }

    /// <summary>The login page of a hotel comes for every name, also past Tor.</summary>
    [Fact]
    public async Task Another_page_is_no_proof() =>
        Assert.Equal(TunnelCarrying.No, await RunAsync((_, _) => "Welcome to our hotel"));

    [Fact]
    public async Task If_the_system_does_not_ask_the_tunnel_for_names_that_is_a_no_at_once()
    {
        Assert.Equal(TunnelCarrying.No, await RunAsync((_, _) => throw new ReasonException(new Reason(ReasonCode.TunnelNotCarrying))));
        Assert.Equal(1, _tries);
    }

    private async Task<TunnelCarrying> RunAsync(Func<WebWay, WebQuestion, string> ask, FakeTorSession? tor = null)
    {
        var proof = new TunnelProof(
            async (way, question, _) =>
            {
                await Task.Yield();
                _tries++;
                return new WebAnswer(ask(way, question), null);
            },
            _time,
            _log.Add).RunAsync(Plan, tor, TestContext.Current.CancellationToken);
        await _time.RunUntilAsync(proof);
        return await proof;
    }
}
