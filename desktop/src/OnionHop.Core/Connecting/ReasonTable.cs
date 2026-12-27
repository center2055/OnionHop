using System.Collections.Immutable;

namespace OnionHop.Core.Connecting;

/// <summary>What follows from a reason.</summary>
public sealed record ReasonRow(
    // Every other way would fail as well, or only the user can change it.
    bool EndsTries,
    // Says something about this network, so the way moves back in the order for a while.
    bool Remember,
    // Null: nothing is broken.
    RouteStop? BreaksAt,
    ImmutableArray<NextStep> NextSteps);

/// <summary>What the user can do now. The best one stands first.</summary>
public enum NextStep
{
    TryAgain,
    CheckConnection,
    SetClock,
    AskTorForBridges,
    AddBridges,
    OpenBridges,

    /// <summary>Let OnionHop choose the way, or if it does already, choose one.</summary>
    OtherWay,

    OtherExit,

    /// <summary>The choice of the exit goes back to automatic, and it connects.</summary>
    AnyExit,

    OtherFirstRelay,

    /// <summary>The same for the first relay.</summary>
    AnyFirstRelay,

    CheckVirusScanner,
    AllowInFirewall,
    CheckUpstreamProxy,
    SendProxyProgramDirect,
    ChangeSharing,
    ChangePort,
    AskForRightsAgain,

    /// <summary>For this time: it needs no rights and no helper.</summary>
    OnlyMyBrowser,

    ShowCommandForRights,
    CloseOldVersion,
    SetProxyByHand,
    ReleaseTraffic,

    /// <summary>Undoes what is left of a tunnel. Asks for the rights of an administrator.</summary>
    Repair,

    CopyReport,
}

/// <summary>One table for the order of tries, the memory of a network and the page.</summary>
public static class ReasonTable
{
    private const bool Ends = true, GoesOn = false, Remembered = true, Forgotten = false;

    public static ReasonRow Of(ReasonCode code) => code switch
    {
        ReasonCode.NoNetwork or ReasonCode.NothingGetsOut =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.CheckConnection, NextStep.TryAgain]),
        ReasonCode.ClockWrong =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.SetClock]),

        ReasonCode.NothingAnswered or ReasonCode.NoConnectionToBridge or ReasonCode.HandshakeNotFinished =>
            new(GoesOn, Remembered, RouteStop.FirstHop, [NextStep.AskTorForBridges, NextStep.AddBridges]),
        ReasonCode.DownloadStalled =>
            new(GoesOn, Remembered, RouteStop.FirstHop, [NextStep.TryAgain]),
        ReasonCode.NoTraffic =>
            new(GoesOn, Remembered, RouteStop.Internet, [NextStep.TryAgain, NextStep.OtherWay]),
        ReasonCode.TransportDidNotStart =>
            new(GoesOn, Forgotten, RouteStop.ThisComputer, [NextStep.CheckVirusScanner, NextStep.CopyReport]),
        ReasonCode.TransportBlockedLocally =>
            new(GoesOn, Forgotten, RouteStop.ThisComputer, [NextStep.AllowInFirewall]),
        ReasonCode.NoBridges =>
            new(GoesOn, Forgotten, RouteStop.FirstHop, [NextStep.AskTorForBridges, NextStep.AddBridges]),
        ReasonCode.OwnBridgesInvalid =>
            new(Ends, Forgotten, RouteStop.FirstHop, [NextStep.OpenBridges]),

        ReasonCode.CountryHasNoExit or ReasonCode.PinnedExitUnavailable =>
            new(Ends, Forgotten, RouteStop.Exit, [NextStep.OtherExit, NextStep.AnyExit]),
        ReasonCode.PinnedFirstRelayUnavailable =>
            new(Ends, Forgotten, RouteStop.FirstHop, [NextStep.OtherFirstRelay, NextStep.AnyFirstRelay]),
        ReasonCode.UpstreamProxyFailed =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.CheckUpstreamProxy]),
        ReasonCode.UpstreamProxyInsideTunnel =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.SendProxyProgramDirect, NextStep.CheckUpstreamProxy]),
        ReasonCode.ShareAddressGone =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.ChangeSharing]),
        ReasonCode.PortBusy =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.ChangePort]),

        ReasonCode.ConfigRefused =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.CopyReport, NextStep.TryAgain]),
        ReasonCode.EngineMissing =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.CheckVirusScanner, NextStep.CopyReport]),
        ReasonCode.EngineStopped =>
            new(GoesOn, Forgotten, RouteStop.ThisComputer, [NextStep.CheckVirusScanner, NextStep.CopyReport]),

        ReasonCode.AdminDeclined =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.AskForRightsAgain, NextStep.OnlyMyBrowser]),
        ReasonCode.NoRightsHere =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.ShowCommandForRights, NextStep.OnlyMyBrowser]),
        ReasonCode.OldVersionRunning =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.CloseOldVersion, NextStep.TryAgain]),
        ReasonCode.HelperDidNotStart or ReasonCode.HelperTooSlow or ReasonCode.TunnelStartFailed or ReasonCode.TunnelStopped or ReasonCode.TunnelNotCarrying =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.TryAgain, NextStep.OnlyMyBrowser, NextStep.CopyReport]),

        ReasonCode.NotInThisVersion =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.OnlyMyBrowser]),
        ReasonCode.SystemProxyNotSet =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.SetProxyByHand]),
        ReasonCode.NoFirewallTool =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.TryAgain, NextStep.OnlyMyBrowser]),
        ReasonCode.BlockNotConfirmed or ReasonCode.BlockNotReleased or ReasonCode.TorOnlyRefused =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.ReleaseTraffic, NextStep.CopyReport]),
        ReasonCode.NotUndone =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.Repair, NextStep.CopyReport]),

        ReasonCode.Canceled =>
            new(Ends, Forgotten, null, []),
        ReasonCode.Internal =>
            new(Ends, Forgotten, RouteStop.ThisComputer, [NextStep.TryAgain, NextStep.CopyReport]),

        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "A reason without a row."),
    };
}
