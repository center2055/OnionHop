using OnionHop.App.Languages;
using OnionHop.Core.Bridges;

namespace OnionHop.App.Bridges;

/// <summary>Why a pasted line is not taken, in words that help to mend it.</summary>
internal static class BridgeProblems
{
    public static string Of(PastedBridge line, Texts texts) => texts.Say(KeyOf(line.Problem), line.Number);

    /// <param name="problem">Null: the line is right, but this version has no program for it.</param>
    private static string KeyOf(BridgeProblem? problem) => problem switch
    {
        null => "bridge.badLater",
        BridgeProblem.UnknownTransport => "bridge.badTransport",
        BridgeProblem.NotSupportedAnyMore => "bridge.badOld",
        BridgeProblem.Address => "bridge.badAddress",
        BridgeProblem.Fingerprint => "bridge.badFingerprint",
        BridgeProblem.ForbiddenCharacter => "bridge.badCharacter",
        BridgeProblem.Argument => "bridge.badArgument",
        BridgeProblem.Cert => "bridge.badCert",
        BridgeProblem.Url => "bridge.badUrl",
        BridgeProblem.Rendezvous => "bridge.badRendezvous",
        BridgeProblem.TooLong => "bridge.badLength",
        _ => "bridge.badLine",
    };
}
