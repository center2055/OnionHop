using System.Net;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Core.Planning;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Connecting;

/// <summary>Every reason there is reaches the page from a whole connection, and everything is undone when it does.</summary>
public sealed class EveryReasonTests
{
    private static readonly ConnectionRequest OneKind = ConnectionBench.Bridges(BridgePolicy.OnlyKind, kind: Transport.Obfs4);

    /// <summary>Canceled is never shown, which other tests see to.</summary>
    public static TheoryData<ReasonCode> Reasons => [.. Enum.GetValues<ReasonCode>().Where(code => code != ReasonCode.Canceled)];

    [Theory]
    [MemberData(nameof(Reasons))]
    public async Task The_page_shows_what_was_wrong(ReasonCode code)
    {
        await using var bench = new ConnectionBench { NoTunnel = code == ReasonCode.NotInThisVersion ? new Reason(code) : null };
        var request = Break(bench, code);
        await bench.ConnectAsync(request);

        var shot = await bench.RunUntilAsync(shot => shot.State is ConnectionState.Failed, step: 5);

        var report = ((ConnectionState.Failed)shot.State).Report;
        Assert.Equal((code, ReasonTable.Of(code).BreaksAt), (report.Main.Code, report.BrokeAt));
        Assert.Equal((false, false, false, null), (bench.AreFilesInUse, shot.SystemProxyOn, shot.CleanUpNeeded, shot.Ports));
        Assert.Equal(bench.Calls.All.Count(call => call == "stop Tor"), bench.Calls.All.Count(call => call == "Tor is gone"));
    }

    private static ConnectionRequest Break(ConnectionBench bench, ReasonCode code)
    {
        switch (code)
        {
            // What this part finds out by itself.
            case ReasonCode.NoNetwork:
                bench.Cards = [];
                return WithoutInternet();
            case ReasonCode.NothingGetsOut:
                return WithoutInternet();
            case ReasonCode.NothingAnswered:
                return StuckAt(0);
            case ReasonCode.TransportDidNotStart:
                return StuckAt(1);
            case ReasonCode.UpstreamProxyFailed:
                return StuckAt(3);
            case ReasonCode.NoConnectionToBridge:
                return StuckAt(5);
            case ReasonCode.HandshakeNotFinished:
                return StuckAt(10);
            case ReasonCode.DownloadStalled:
                return StuckAt(40);
            case ReasonCode.TransportBlockedLocally:
                bench.OnTest = (order, _) => Task.FromResult(BridgeTestResult.None with { Answered = order.Plan.Attempts[0].Bridges });
                return StuckAt(5);
            case ReasonCode.NoTraffic:
                bench.OnCheck = _ => Task.FromResult<Reason?>(new Reason(ReasonCode.NoTraffic));
                return OneKind;
            case ReasonCode.NoBridges:
                bench.Known = [];
                return OneKind;
            case ReasonCode.OwnBridgesInvalid: // (#70)
                return ConnectionBench.Bridges(BridgePolicy.Own);
            case ReasonCode.ShareAddressGone: // (#89)
                return ConnectionBench.OnlyPorts with { Share = new LanShare(IPAddress.Parse("192.168.7.7")) };
            case ReasonCode.OldVersionRunning:
                bench.IsOldVersionOpen = true;
                return ConnectionBench.Request;
            case ReasonCode.NotInThisVersion:
                return ConnectionBench.Whole;
            case ReasonCode.TunnelNotCarrying:
                bench.OnTunnelCheck = _ => Task.FromResult(TunnelCarrying.No);
                return ConnectionBench.Whole;
            case ReasonCode.TunnelStopped:
                bench.OnTunnelCheck = _ =>
                {
                    bench.Helper.Say(new HelperEvent.StateChanged(new HelperState(TunnelState.Off, BlockState.Off, false, TorOnlyState.Off)));
                    return Task.FromResult(TunnelCarrying.Yes);
                };
                return ConnectionBench.Whole;
            case ReasonCode.UpstreamProxyInsideTunnel: // (#80)
                bench.TunnelProblem = new Reason(code);
                return ConnectionBench.Whole;
            case ReasonCode.Internal:
                bench.OnFiles = _ => throw new InvalidOperationException();
                return ConnectionBench.Request;

            // What the engine says.
            case ReasonCode.ClockWrong:
                bench.Engine.Script = session => session.Report(30, code);
                return OneKind;
            case ReasonCode.PinnedExitUnavailable or ReasonCode.PinnedFirstRelayUnavailable or ReasonCode.EngineStopped or ReasonCode.PortBusy:
                bench.Engine.Script = session => session.Exit(code);
                return OneKind;
            case ReasonCode.CountryHasNoExit or ReasonCode.ConfigRefused:
                bench.Engine.OnStart = _ => throw new ReasonException(new Reason(code));
                return OneKind;

            // What the other parts say.
            case ReasonCode.EngineMissing:
                bench.OnFiles = _ => throw new ReasonException(new Reason(code));
                return ConnectionBench.Request;
            case ReasonCode.SystemProxyNotSet:
                bench.Proxy.OnSet = _ => Task.FromResult<Reason?>(new Reason(code));
                return ConnectionBench.Request;
            case ReasonCode.AdminDeclined or ReasonCode.NoRightsHere or ReasonCode.HelperDidNotStart or ReasonCode.HelperTooSlow:
                bench.Helper.AnswerToPermission = new Reason(code);
                return ConnectionBench.Blocked;
            case ReasonCode.TunnelStartFailed or ReasonCode.NoFirewallTool or ReasonCode.BlockNotConfirmed or ReasonCode.TorOnlyRefused or ReasonCode.NotUndone:
                bench.Helper.AnswerToStart = new Reason(code);
                return ConnectionBench.Blocked;
            case ReasonCode.BlockNotReleased:
                // Taken away while the tunnel stays.
                bench.Helper.AnswerToRelease = new Reason(code);
                bench.Service.Changed += shot =>
                {
                    if (shot is { State: ConnectionState.Connected, Tunnel: TunnelCarrying.Yes }) _ = bench.Service.ApplyAsync(ConnectionBench.Whole);
                };
                return ConnectionBench.Blocked;
            default:
                throw new ArgumentOutOfRangeException(nameof(code), code, "Nobody has said how to get there.");
        }

        ConnectionRequest StuckAt(int percent)
        {
            bench.Engine.Script = session => session.Report(percent);
            return OneKind;
        }

        ConnectionRequest WithoutInternet()
        {
            bench.OnInternet = _ => Task.FromResult(false);
            return StuckAt(5);
        }
    }
}
