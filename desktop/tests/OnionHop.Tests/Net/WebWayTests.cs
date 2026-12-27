using OnionHop.Core.Connecting;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

public sealed class WebWayTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly Reason Silence = new(ReasonCode.NothingAnswered);
    private static readonly UpstreamProxy Proxy = new(UpstreamProxyKind.Socks5, "proxy.example", 1080, null, null);

    [Fact]
    public void New_bridges_come_through_Tor_or_while_nothing_runs_past_it()
    {
        var onTheWay = new LocalPorts(9150, null, []);
        Assert.Equal(WebWay.ThroughTor.ForLists(9150), WebWay.ForBridges(In(new ConnectionState.Connected(Noon, Way.Direct, null)) with { Ports = onTheWay }, Proxy));
        Assert.Equal(new WebWay.Direct(), WebWay.ForBridges(In(new ConnectionState.Off()), null));
        Assert.Equal(new WebWay.ThroughProxy(Proxy), WebWay.ForBridges(In(new ConnectionState.Failed(FailureReport.Of(Silence))), Proxy));
    }

    /// <summary>Whoever was just in Tor would show the provider in this moment what he is looking for.</summary>
    [Fact]
    public void Nothing_goes_past_Tor_for_new_bridges_while_a_connection_is_made_or_ends()
    {
        ConnectionState[] between =
        [
            new ConnectionState.NeedsPermission(), new ConnectionState.Preparing(PrepareStep.Files), new ConnectionState.Connecting(Try, 1), new ConnectionState.Checking(Try),
            new ConnectionState.Reconnecting(Silence, null, null), new ConnectionState.NoInternet(Noon), new ConnectionState.Disconnecting(),
        ];
        Assert.All(between, state => Assert.Null(WebWay.ForBridges(In(state), Proxy)));
    }

    private static Attempt Try => new(1, Way.Direct, AttemptOrigin.General, Noon, TimeSpan.Zero, 0, BootstrapStage.NotStarted, 0, null, AttemptResult.Running, null);

    private static Snapshot In(ConnectionState state) => Snapshot.Off with { State = state };
}
