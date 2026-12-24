namespace OnionHop.Core.Bridges;

/// <summary>What became of one line of text.</summary>
public abstract record BridgeCheck
{
    private BridgeCheck() { }

    public sealed record Valid(BridgeLine Line) : BridgeCheck;

    /// <summary>The number of the line and not its text, because a refused line can still name a private bridge (#81).</summary>
    public sealed record Invalid(int LineNumber, BridgeProblem Problem, Transport? Transport = null) : BridgeCheck;
}

/// <summary>Why a line cannot be used. The app has one sentence for each.</summary>
public enum BridgeProblem
{
    NotABridge,
    UnknownTransport,

    /// <summary>A kind that 3.x had, such as conjure (#64).</summary>
    NotSupportedAnyMore,

    Address,
    Fingerprint,
    ForbiddenCharacter,

    /// <summary>An argument that is not key=value, a key that is there twice, or any argument of a plain bridge.</summary>
    Argument,

    /// <summary>obfs4: cert or iat-mode is missing or damaged.</summary>
    Cert,

    /// <summary>webtunnel or meek: the address or a front is missing or damaged.</summary>
    Url,

    /// <summary>snowflake: not exactly one valid way to reach the broker.</summary>
    Rendezvous,

    /// <summary>More settings than Tor can hand to a bridge program (#93).</summary>
    TooLong,
}
