using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.App.Logs;

/// <summary>
/// Says for the log what the connection does. Core only writes what goes wrong inside of it. No address, no relay and no
/// country is named, because people post the log in public.
/// </summary>
internal static class Diary
{
    /// <summary>What was asked for.</summary>
    public static string Of(ConnectionRequest request) => $"Connect: {NameOf(request.Coverage)}, way to Tor {NameOf(request.Bridges)}, {NameOf(request.Route)}{EngineOf(request)}";

    /// <summary>What has changed since the snapshot before.</summary>
    public static IEnumerable<string> News(Snapshot before, Snapshot now)
    {
        // A new connect starts a new list.
        var known = now.Attempts.Length < before.Attempts.Length || (!before.Attempts.IsEmpty && before.Attempts[0].StartedAt != now.Attempts[0].StartedAt) ? [] : before.Attempts;
        for (var i = 0; i < now.Attempts.Length; i++)
        {
            var (old, attempt) = (i < known.Length ? known[i] : null, now.Attempts[i]);
            if (old is null) yield return $"{NameOf(attempt)}{BridgesOf(attempt)}";
            if (attempt.Result != (old?.Result ?? AttemptResult.Running)) yield return EndOf(attempt);
        }

        if (now.Ports is { } ports && ports != before.Ports) yield return PortsOf(ports);
        if (now.SystemProxyOn != before.SystemProxyOn) yield return now.SystemProxyOn ? "The system proxy is on" : "The system proxy is off";
        if (now.Tunnel != before.Tunnel && NameOf(now.Tunnel) is { } tunnel) yield return tunnel;
        if (BlockOf(now) is var block && block != BlockOf(before)) yield return block;
        if (now.TorOnly != before.TorOnly) yield return NameOf(now.TorOnly);
        foreach (var notice in Enum.GetValues<ConnectionNotices>())
        {
            if (now.Notices.HasFlag(notice) && !before.Notices.HasFlag(notice) && NameOf(notice) is { } name) yield return $"Warning: {name}";
        }

        if (now.CleanUpNeeded && !before.CleanUpNeeded) yield return "Warning: Something on this computer could not be put back";
        if (now.State != before.State && NewsOf(before.State, now.State) is { } state) yield return state;
    }

    private static string? NewsOf(ConnectionState before, ConnectionState now) => now switch
    {
        _ when now.GetType() == before.GetType() && now is not ConnectionState.Failed => null,
        ConnectionState.NeedsPermission => "Waiting for the rights of an administrator",
        ConnectionState.Checking => "Tor is ready. Checking whether a website answers through it",
        ConnectionState.Connected => "Connected",
        ConnectionState.Reconnecting { Cause: var cause } => $"Warning: The connection was lost: {cause}",
        ConnectionState.NoInternet => "Warning: This computer has no internet. OnionHop goes on when it is back",
        ConnectionState.Failed { Report.Main: var reason } => $"Error: Could not connect: {reason}",
        ConnectionState.Off => "Disconnected",
        _ => null,
    };

    private static string NameOf(Attempt attempt) => $"Try {attempt.Number}, {NameOf(attempt.Way.Transport)}{(attempt.Way.ViaAmpCache ? " through the AMP cache" : "")}";

    private static string BridgesOf(Attempt attempt) => attempt switch
    {
        { BridgesOffered: 0 } => "",
        { BridgesAnswered: { } answered } => $": {attempt.BridgesOffered} bridges, {answered} of them answered before",
        _ => $": {attempt.BridgesOffered} bridges",
    };

    private static string EndOf(Attempt attempt)
    {
        var seconds = $"{Math.Max(0, (int)attempt.Elapsed.TotalSeconds)} seconds";
        return attempt.Result switch
        {
            AttemptResult.Works => $"{NameOf(attempt)}: works after {seconds}",
            AttemptResult.Canceled => $"{NameOf(attempt)}: ended after {seconds}",
            _ when attempt.Percent == 0 => $"Warning: {NameOf(attempt)}: no answer after {seconds}{WhyOf(attempt)}",
            _ => $"Warning: {NameOf(attempt)}: stopped at {attempt.Percent}% after {seconds}{WhyOf(attempt)}",
        };
    }

    private static string WhyOf(Attempt attempt) => attempt.Reason is { } why ? $", {why}" : "";

    private static string PortsOf(LocalPorts ports) =>
        $"Tor listens at 127.0.0.1:{ports.Socks}{(ports.Http is { } http ? $" and for HTTP at 127.0.0.1:{http}" : "")}{(ports.Shared.IsDefaultOrEmpty ? "" : ". Other devices can use it too")}";

    private static string? NameOf(TunnelCarrying tunnel) => tunnel switch
    {
        TunnelCarrying.Yes => "The tunnel carries the traffic",
        TunnelCarrying.No => "Warning: Nothing goes through the tunnel",
        TunnelCarrying.NotSure => "Warning: It is not certain that everything goes through the tunnel",
        _ => null,
    };

    /// <summary>One with a hole is not off, because it still closes most of the network.</summary>
    private static string BlockOf(Snapshot now) => now switch
    {
        { HasBlock: false } => "The block is off",
        { TrafficBlocked: false } => "Warning: A part of the block is missing, so something can get out past Tor",
        { BlocksOnlyApps: true } => "The block is on: the chosen apps do not get past the tunnel",
        _ => "The block is on: nothing gets past the tunnel",
    };

    private static string NameOf(TorOnlyState torOnly) => torOnly switch
    {
        TorOnlyState.On => "Tor-only mode is on: the Windows firewall lets only Tor out",
        TorOnlyState.Damaged => "Warning: Tor-only mode is on, but the Windows firewall lets other programs out",
        _ => "Tor-only mode is off",
    };

    private static string? NameOf(ConnectionNotices notice) => notice switch
    {
        ConnectionNotices.NoDesktop => "There is no desktop here whose proxy could be set",
        ConnectionNotices.SystemProxyTakenAway => "Another program has changed the system proxy, so what uses it does not go through Tor",
        ConnectionNotices.OtherExit => "The chosen exit relay is gone, so another one is used",
        ConnectionNotices.BlockDamaged or ConnectionNotices.BlockWasDamaged => null, // The lines about the block say it.
        ConnectionNotices.ForeignProxy => "The system is set to a proxy that is not from OnionHop, so what uses it may not go through Tor",
        ConnectionNotices.NoIpv6InTunnel => "The system gives the tunnel no address for IPv6, so only IPv4 goes through it",
        ConnectionNotices.WereOutside => "The tunnel was away for a moment, and what programs sent then can have gone out past Tor",
        ConnectionNotices.OldConnections => "Programs that were online before the tunnel came can keep their old connections past Tor",
        _ => $"{notice}",
    };

    public static string NameOf(Coverage? coverage) => coverage switch
    {
        Coverage.Browser => "only the browser",
        Coverage.SomeApps => "chosen apps",
        Coverage.WholeComputer => "the whole computer",
        Coverage.PortOnly => "only what is pointed at the ports",
        _ => "nothing",
    };

    public static string NameOf(BridgeChoice bridges) => bridges.Policy switch
    {
        BridgePolicy.Automatic => "automatic",
        BridgePolicy.Never => "without a bridge",
        BridgePolicy.Always => "with a bridge",
        BridgePolicy.Own => "with own bridges",
        BridgePolicy.FirstKind => $"automatic, first {NameOf(bridges.Kind ?? Transport.Direct)}",
        _ => $"only {NameOf(bridges.Kind ?? Transport.Direct)}",
    };

    private static string NameOf(RouteChoice route) => $"{NameOf(route.Exit, "exit")}{(route.First is null ? "" : $", {NameOf(route.First, "first relay")}")}";

    /// <summary>Which one it is says where somebody seems to be.</summary>
    private static string NameOf(RelayPin? pin, string place) => pin switch
    {
        RelayPin.Country => $"chosen country for the {place}",
        RelayPin.Relay => $"one chosen relay for the {place}",
        _ => $"any {place}",
    };

    private static string EngineOf(ConnectionRequest request) => request.Engine == TorEngineKind.ArtiHop ? ", engine ArtiHop" : "";

    public static string NameOf(Transport kind) => kind switch
    {
        Transport.Direct => "without a bridge",
        Transport.Plain => "plain bridge",
        Transport.Obfs4 => "obfs4",
        Transport.Meek => "meek",
        _ => $"{kind}",
    };
}
