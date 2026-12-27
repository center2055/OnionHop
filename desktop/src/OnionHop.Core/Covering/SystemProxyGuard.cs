using System.Globalization;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Covering;

/// <summary>Whose proxy the system has right now.</summary>
public enum ProxyOwner
{
    /// <summary>None is set. While connected this means that somebody has reset ours.</summary>
    Nobody,

    Own,

    /// <summary>Left behind by an OnionHop that is gone. Nobody listens there, so no website opens.</summary>
    OwnOld,

    /// <summary>Of a company, another program, or another OnionHop that is running.</summary>
    Foreign,
}

public enum ProxyMoment
{
    /// <summary>The program starts. The last time it may have crashed.</summary>
    ProgramStart,

    /// <summary>Real data comes through Tor for the first time.</summary>
    Connected,

    /// <summary>Later, again and again, until the end.</summary>
    WhileConnected,

    /// <summary>The user disconnects, the program ends or the connection has failed.</summary>
    End,
}

public enum ProxyStep
{
    Nothing,
    Set,

    /// <summary>Puts back what was there before, but only where our own values still stand.</summary>
    PutBack,

    /// <summary>Tells the user that programs which follow the system may not go through Tor. Nothing is changed.</summary>
    Warn,
}

/// <summary>
/// Decides what happens to the proxy of the system, for all systems alike. An old one of ours is removed, one of somebody
/// else is never changed behind the user's back, and one that got lost is put back once (3.7.5, 3.13).
/// </summary>
public static class SystemProxyGuard
{
    /// <summary>Stands for the address of a script when the system searches the network for a proxy by itself.</summary>
    public const string Searched = "wpad";

    private const string Here = "127.0.0.1:";

    /// <summary>3.x took the next free port when one was in use, at most so many further.</summary>
    private const int MostStepsOfOldVersion = 30;

    /// <param name="moment">What happens right now.</param>
    /// <param name="owner">What was found.</param>
    /// <param name="coverage">Only the browser mode has a system proxy.</param>
    /// <param name="wasPutBack">It got lost once already in this connection. Whoever takes it away twice means it.</param>
    public static ProxyStep Decide(ProxyMoment moment, ProxyOwner owner, Coverage coverage, bool wasPutBack) => (moment, owner) switch
    {
        (ProxyMoment.End, _) => ProxyStep.PutBack,
        (ProxyMoment.ProgramStart, _) => owner == ProxyOwner.OwnOld ? ProxyStep.PutBack : ProxyStep.Nothing,
        (ProxyMoment.Connected, ProxyOwner.OwnOld) when coverage is not Coverage.Browser => ProxyStep.PutBack,

        // The tunnel only sees the program behind that proxy, and not who asks it.
        (_, ProxyOwner.Foreign) when coverage is Coverage.SomeApps or Coverage.WholeComputer => ProxyStep.Warn,
        _ when coverage is not Coverage.Browser => ProxyStep.Nothing,

        // The user asked for it. A foreign one is written down and comes back at the end.
        (ProxyMoment.Connected, _) => ProxyStep.Set,

        (_, ProxyOwner.Own) => ProxyStep.Nothing,
        (_, ProxyOwner.Foreign) => ProxyStep.Warn,
        _ => wasPutBack ? ProxyStep.Warn : ProxyStep.Set,
    };

    /// <summary>What the system has to say when our proxy is set.</summary>
    public static ProxyState Own(LocalPorts ports, bool socksOnly) =>
        new(socksOnly || ports.Http is null ? null : At(ports.Http.Value), At(ports.Socks), AutoConfigUrl: null);

    /// <param name="now">What the system says.</param>
    /// <param name="own">What we have set. Null: nothing.</param>
    /// <param name="isListening">Whether any program listens at a port of this computer.</param>
    public static ProxyOwner OwnerOf(ProxyState now, ProxyState? own, Func<int, bool> isListening)
    {
        if (now == own) return ProxyOwner.Own;
        if (now == new ProxyState(null, null, null)) return ProxyOwner.Nobody;
        return IsLeftByOldVersion(now, isListening) ? ProxyOwner.OwnOld : ProxyOwner.Foreign;
    }

    /// <summary>
    /// 3.x wrote down nothing about its proxy, so a crashed one is known by its ports only. People also set such an
    /// address by hand, for example for a Tor of their own, so it counts only if nobody listens there. It never switched
    /// off that Windows searches for a proxy by itself, which a fresh Windows does.
    /// </summary>
    private static bool IsLeftByOldVersion(ProxyState now, Func<int, bool> isListening) =>
        now.AutoConfigUrl is null or Searched
        && PortOf(now.Socks, Contracts.LocalPorts.Socks) is { } socks && !isListening(socks)
        && (now.Http is null || (PortOf(now.Http, Contracts.LocalPorts.Http) is { } http && !isListening(http)));

    private static int? PortOf(string? proxy, int firstPort) =>
        proxy is not null && proxy.StartsWith(Here, StringComparison.Ordinal)
        && int.TryParse(proxy.AsSpan(Here.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
        && port >= firstPort && port <= firstPort + MostStepsOfOldVersion
            ? port
            : null;

    private static string At(int port) => string.Create(CultureInfo.InvariantCulture, $"{Here}{port}");
}
