using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Platform;

/// <summary>What a problem of the helper means for the user.</summary>
internal static class HelperReasons
{
    public static Reason Of(HelperEvent.Failed failed) => new(failed.Problem switch
    {
        HelperProblem.OtherProtocol => ReasonCode.HelperDidNotStart,
        // Its next steps fit: a virus scanner takes the file away or changes it.
        HelperProblem.CoreNotTrusted => ReasonCode.EngineMissing,
        HelperProblem.TunnelDidNotStart or HelperProblem.DnsNotSet => ReasonCode.TunnelStartFailed,
        HelperProblem.NoFirewallTool => ReasonCode.NoFirewallTool,
        HelperProblem.BlockNotConfirmed => ReasonCode.BlockNotConfirmed,
        HelperProblem.BlockNotReleased => ReasonCode.BlockNotReleased,
        HelperProblem.TorOnlyRefused => ReasonCode.TorOnlyRefused,
        // A plan that the helper refuses is a mistake of the app.
        HelperProblem.PlanRefused or HelperProblem.Internal => ReasonCode.Internal,
        HelperProblem.NotUndone => ReasonCode.NotUndone,
        _ => throw new ArgumentOutOfRangeException(nameof(failed)),
    }, $"{failed.Problem}: {failed.Detail}");
}
