using System.Text.Json.Serialization;

namespace OnionHop.Tunnel;

/// <summary>Everything the helper tells the app. The first three are answers to a command, the others can come at any time.</summary>
[JsonPolymorphic]
[JsonDerivedType(typeof(Welcome), nameof(Welcome))]
[JsonDerivedType(typeof(Done), nameof(Done))]
[JsonDerivedType(typeof(Failed), nameof(Failed))]
[JsonDerivedType(typeof(StateChanged), nameof(StateChanged))]
[JsonDerivedType(typeof(CoreExited), nameof(CoreExited))]
[JsonDerivedType(typeof(ListLeftOut), nameof(ListLeftOut))]
[JsonDerivedType(typeof(NotUndone), nameof(NotUndone))]
[JsonDerivedType(typeof(LogLine), nameof(LogLine))]
public abstract record HelperEvent
{
    private HelperEvent() { }

    /// <summary>
    /// The answer to Hello. <paramref name="Code"/> is the one-time code from the helper's start line: only with it the app
    /// knows that the helper it started has connected, and not some other program.
    /// </summary>
    public sealed record Welcome(int Protocol, string Code, HelperState State, Leftovers Found) : HelperEvent
    {
        public override string ToString() => $"Welcome, protocol {Protocol}, {State}, {Found}";
    }

    public sealed record Done : HelperEvent;

    /// <summary>The detail is English and only for the log.</summary>
    public sealed record Failed(HelperProblem Problem, string Detail) : HelperEvent;

    public sealed record StateChanged(HelperState State) : HelperEvent;

    /// <summary>The tunnel program ended by itself. The state that follows says whether the helper starts it again.</summary>
    public sealed record CoreExited(int Code, CoreProblem Problem) : HelperEvent;

    /// <summary>The tunnel program could not read this site list, so the tunnel runs without it (#68).</summary>
    public sealed record ListLeftOut(string Name) : HelperEvent;

    /// <summary>
    /// Something of a tunnel could not be put back, of this one or of one that an earlier helper has left. The helper tries it
    /// again at its next start and with <see cref="HelperCommand.Repair"/>. The text is English and only for the log.
    /// </summary>
    public sealed record NotUndone(string What) : HelperEvent;

    /// <summary>For the log and not cleaned: a line of the tunnel program can hold addresses and sites.</summary>
    public sealed record LogLine(string Text) : HelperEvent
    {
        /// <summary>Stands before what the tunnel program says, so that nobody takes it for the words of the helper.</summary>
        public const string OfTheProgram = "Tunnel program: ";
    }
}

public sealed record HelperState(
    TunnelState Tunnel,
    BlockState Blocking,
    // The block closes only the chosen programs, and the looking up of names for all.
    bool BlocksOnlyApps,
    TorOnlyState TorOnly);

public enum BlockState
{
    Off,

    /// <summary>The block stands and was read back.</summary>
    On,

    /// <summary>A part of it is missing. Most of the network is closed, but something may get out. The app calls this neither on nor off.</summary>
    Damaged,
}

public enum TunnelState
{
    Off,

    /// <summary>Also while the helper starts the tunnel program again. Without the block programs are outside meanwhile.</summary>
    Starting,

    /// <summary>A test name got an address from the tunnel. That the tunnel program runs proves nothing: names can still go past it.</summary>
    Running,
}

/// <summary>What the helper found at its start that no running OnionHop owns.</summary>
public sealed record Leftovers(
    // An adapter, a tunnel program or its routing rules.
    bool Tunnel,
    bool Block,
    bool Dns,
    // Firewall rules, tasks or DNS rules of OnionHop 3.
    bool OldVersion);

/// <summary>Why the tunnel program ended.</summary>
public enum CoreProblem
{
    Unknown,

    /// <summary>The system gives the tunnel no IPv6 address. It works without one (#81).</summary>
    Ipv6AddressRefused,

    /// <summary>The adapter of the last session is not gone yet.</summary>
    AdapterStillThere,

    ConfigRefused,
}

/// <summary>Why the helper did not carry out a command.</summary>
public enum HelperProblem
{
    /// <summary>App and helper are from different versions.</summary>
    OtherProtocol,

    /// <summary>The plan is outside the limits of <see cref="PlanCheck"/>.</summary>
    PlanRefused,

    /// <summary>The tunnel program is missing, is not the file that belongs to this version, or lies where others can change it.</summary>
    CoreNotTrusted,

    TunnelDidNotStart,

    /// <summary>Linux: neither nftables nor iptables is installed, so nothing can be blocked.</summary>
    NoFirewallTool,

    BlockNotConfirmed,
    BlockNotReleased,
    DnsNotSet,
    TorOnlyRefused,

    /// <summary>Something could not be put back as it was.</summary>
    NotUndone,

    Internal,
}
