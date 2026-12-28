using System.Globalization;
using OnionHop.Core.Bridges;
using OnionHop.Core.Bridges.Testing;
using OnionHop.Core.Connecting;
using OnionHop.Tunnel;

namespace OnionHop.Cli;

/// <summary>One line for people. A problem goes to the errors.</summary>
internal sealed record ReportLine(string Text, bool IsProblem = false);

/// <summary>Makes text from what the program knows, and nothing else.</summary>
internal static class TextReport
{
    /// <summary>Of a long list only the first ones are worth a look.</summary>
    private const int MostRows = 15;

    /// <summary>What is new since the snapshot before.</summary>
    public static IEnumerable<ReportLine> News(Snapshot before, Snapshot now)
    {
        foreach (var attempt in now.Attempts.Where(attempt => attempt.Result == AttemptResult.Failed && !before.Attempts.Contains(attempt)))
        {
            yield return new($"{Sentences.Of(attempt.Way)} did not work after {Seconds(attempt.Elapsed)}: {(attempt.Reason is { } why ? Sentences.Of(why) : "")}");
        }

        // One with a hole is said below, among the notices.
        if (now.TrafficBlocked && !before.HasBlock) yield return new(now.BlocksOnlyApps ? "The block stands: the chosen programs get out only through the tunnel." : "The block stands: nothing reaches the internet past the tunnel.");
        if (before.HasBlock && !now.HasBlock) yield return new("The block is lifted.");
        if (OfState(before, now) is { } line) yield return line;
        if (now.HasBlock && now.State is ConnectionState.Failed && before.State is not ConnectionState.Failed)
        {
            yield return new($"The block stays, so that nothing gets out past Tor by surprise. {Sentences.OfBlock(now)} The command disconnect lifts it.", IsProblem: true);
        }

        foreach (var notice in Notices(now).Except(Notices(before))) yield return new(notice, IsProblem: true);
        if (now.State is not ConnectionState.Connected connected) yield break;

        var wasConnected = before.State as ConnectionState.Connected;
        if (wasConnected is null)
        {
            if (now.Ports?.Shared is { IsDefaultOrEmpty: false } shared)
            {
                yield return new($"Shared with your network: SOCKS {string.Join(", ", shared)}. Anyone who can reach it can use it.");
            }
        }
        else if (connected.Exit is { } exit && exit != wasConnected.Exit)
        {
            yield return new($"Tor exit IP: {exit.Address}");
        }

        if (DoesNotTell(now) && !DoesNotTell(before)) yield return new("ArtiHop does not tell where it comes out, and that can change at any time.");

        if (now.Tunnel is TunnelCarrying.No or TunnelCarrying.NotSure && (wasConnected is null || now.Tunnel != before.Tunnel))
        {
            yield return new(now.Tunnel == TunnelCarrying.No ? "Nothing goes through the tunnel." : "It is not certain that everything goes through the tunnel.", IsProblem: true);
        }
        else if (wasConnected is not null && now.Tunnel == TunnelCarrying.Yes && before.Tunnel is TunnelCarrying.No or TunnelCarrying.NotSure)
        {
            yield return new("Programs go through the tunnel again.");
        }
    }

    /// <summary>All there is to know, for status.</summary>
    public static IEnumerable<string> Dashboard(Snapshot now, DateTimeOffset time)
    {
        yield return Row("State", StateOf(now.State));
        if (now.State is ConnectionState.Connecting { Now: var attempt }) yield return Row("Progress", $"{attempt.Percent} percent, {Sentences.Of(attempt.Reached)}");
        if (now.State is ConnectionState.Failed { Report.Main: var failure }) yield return Row("Reason", Sentences.Of(failure));
        if (now.State is ConnectionState.Connected { Way: var way }) yield return Row("Way", Sentences.Of(way));
        yield return Row("Public IP", ExitOf(now));
        if (now.Ports is { } ports)
        {
            yield return Row("SOCKS", $"127.0.0.1:{ports.Socks}");
            yield return Row("HTTP", ports.Http is { } http ? $"127.0.0.1:{http}" : "off");
            if (!ports.Shared.IsDefaultOrEmpty) yield return Row("LAN", string.Join(", ", ports.Shared));
        }

        yield return Row("System proxy", now.SystemProxyOn ? "on" : "off");
        if (now.State is ConnectionState.Connected && now.Tunnel != TunnelCarrying.NotApplicable)
        {
            yield return Row("Tunnel", now.Tunnel switch
            {
                TunnelCarrying.Yes => "on",
                TunnelCarrying.No => "nothing goes through it right now",
                _ => "it is not certain that everything goes through it",
            });
        }

        if (now.TrafficBlocked) yield return Row("Block", now.BlocksOnlyApps ? "on, for the chosen programs" : "on");
        if (now.TorOnly == TorOnlyState.On) yield return Row("Tor-only", "on");
        if (now.State is ConnectionState.Connected { Since: var since }) yield return Row("Uptime", Duration(time - since));
        if (now.Traffic is { } traffic) yield return Row("Traffic", $"down {Bytes(traffic.Down)}   up {Bytes(traffic.Up)}");
        foreach (var notice in Notices(now)) yield return Row("Attention", notice);
        if (now.CleanUpNeeded) yield return Row("Attention", $"{Sentences.OfLeftovers(now)} {Sentences.TryAgainHere}");

        static string Row(string name, string value) => $"  {name,-12}: {value}";
    }

    /// <summary>The most important of it in one line, for watch.</summary>
    public static string Short(Snapshot now) => string.Join("   ",
    [
        StateOf(now.State),
        $"IP {ExitOf(now)}",
        .. now.Traffic is { } traffic ? [$"down {Bytes(traffic.Down)}", $"up {Bytes(traffic.Up)}"] : Array.Empty<string>(),
    ]);

    /// <summary>What a test of bridges has shown.</summary>
    /// <param name="report">The test.</param>
    /// <param name="what">Such as "obfs4 bridges".</param>
    public static IEnumerable<string> Scan(BridgeTestReport report, string what)
    {
        var answered = report.Bridges.Where(tested => tested.Answer == TestAnswer.Works).OrderBy(tested => tested.Milliseconds).ToList();
        if (answered.Count > 0) yield return $"{answered.Count} of {report.Asked} {what} answered, the fastest first:";
        else if (report.Asked > 0) yield return $"None of {report.Asked} {what} answered. This network may block them.";

        foreach (var tested in answered.Take(MostRows)) yield return $"  {tested.Milliseconds,5} ms  {PlaceOf(tested.Bridge)}";
        if (answered.Count > MostRows) yield return $"  ... and {answered.Count - MostRows} more.";
        if (report.Asked < report.Bridges.Length) yield return $"Could not be tested: {report.Bridges.Length - report.Asked}.";
        if (report.HasNamesInTunnel) yield return "Some bridges behind a website cannot be tested while a tunnel or VPN runs. Stop it, then scan again.";
    }

    /// <summary>What is different from what was asked for. A server without a desktop is connected all the same (#89).</summary>
    private static IEnumerable<string> Notices(Snapshot now)
    {
        if (now.Notices.HasFlag(ConnectionNotices.NoDesktop)) yield return $"There is no desktop here whose proxy could be set, so tell your programs where Tor is: {Ports(now)}";
        if (now.Notices.HasFlag(ConnectionNotices.SystemProxyTakenAway)) yield return $"Another program has changed the proxy of the system. Programs that use it do not go through Tor any more. Tor is at {Ports(now)}";
        if (now.Notices.HasFlag(ConnectionNotices.OtherExit)) yield return "The chosen exit relay is gone, so another one is used until it is back.";
        if (now.Notices.HasFlag(ConnectionNotices.BlockDamaged)) yield return "A part of the block is missing, so something may get out past Tor.";
        else if (now.Notices.HasFlag(ConnectionNotices.BlockWasDamaged)) yield return "A part of the block was missing. It is whole again, but something may have got out past Tor until then.";
        if (now.TorOnly == TorOnlyState.Damaged) yield return Sentences.TorOnlyDamaged;
        if (now.Notices.HasFlag(ConnectionNotices.ForeignProxy)) yield return "The system is set to a proxy that is not from OnionHop. Programs that use it may not go through Tor. If websites do not open, switch that proxy off.";
        if (now.Notices.HasFlag(ConnectionNotices.NoIpv6InTunnel)) yield return "IPv6 is switched off in parts of this system, so the tunnel has only IPv4. Most websites open all the same.";
        if (now.Notices.HasFlag(ConnectionNotices.WereOutside)) yield return "The tunnel was away for a moment. What programs sent in that time may have gone out past Tor, and connections that they opened then can stay there. Close those programs and open them again.";
        if (now.Notices.HasFlag(ConnectionNotices.OldConnections)) yield return "Programs that were online before can keep their old connections past Tor. Close them and open them again.";
        if (!now.ListsLeftOut.IsEmpty) yield return $"Some rules for sites do nothing now, because their lists are missing or broken: {string.Join(", ", now.ListsLeftOut)}. OnionHop loads them through Tor. They count from the next connect on.";
    }

    /// <summary>
    /// Where the way to the bridge begins. The address in the line is made up if it has a website or a front. Of a website
    /// only the name: the rest of its address is the key to the bridge, and people show their screen to others.
    /// </summary>
    private static string PlaceOf(BridgeLine line)
    {
        if (line.Args.FirstOrDefault(argument => argument.Key is "fronts" or "front").Value is { } fronts) return fronts;
        if (Uri.TryCreate(line.Args.FirstOrDefault(argument => argument.Key == "url").Value, UriKind.Absolute, out var site)) return site.Host;
        return line.Host.Contains(':', StringComparison.Ordinal) ? $"[{line.Host}]:{line.Port}" : $"{line.Host}:{line.Port}";
    }

    private static bool DoesNotTell(Snapshot now) => now.State is ConnectionState.Connected && now.Route.Knowledge == RouteKnowledge.EngineDoesNotTell;

    private static ReportLine? OfState(Snapshot before, Snapshot now) => now.State switch
    {
        _ when now.State == before.State => null,
        ConnectionState.Off => new(before.State is ConnectionState.Disconnecting ? "Disconnected." : "The connection is over."),
        ConnectionState.NeedsPermission => new("Waiting for the rights of an administrator..."),
        ConnectionState.Preparing { Step: var step } => new(step switch
        {
            PrepareStep.Files => "Preparing Tor...",
            PrepareStep.Network => "Looking at the network...",
            _ => "Looking for bridges...",
        }),
        ConnectionState.Connecting { Now: var attempt, Planned: var planned } => OfAttempt((before.State as ConnectionState.Connecting)?.Now, attempt, planned),
        ConnectionState.Checking => before.State is ConnectionState.Checking ? null : new("Checking whether data comes through Tor..."),
        ConnectionState.Connected connected => before.State is ConnectionState.Connected ? null : new(OfConnected(now, connected)),
        ConnectionState.Reconnecting { Cause: var cause } =>
            before.State is ConnectionState.Reconnecting old && old.Cause == cause ? null : new($"The connection was lost and is being made again. {Sentences.Of(cause)}", IsProblem: true),
        ConnectionState.NoInternet => before.State is ConnectionState.NoInternet ? null : new("There is no internet right now. OnionHop goes on when it is back.", IsProblem: true),
        ConnectionState.Failed { Report.Main: var reason } => new($"Not connected. {Sentences.Of(reason)}", IsProblem: true),
        _ => null,
    };

    private static ReportLine? OfAttempt(Attempt? before, Attempt now, int planned)
    {
        if (before?.Number != now.Number) return new($"[{now.Number}/{planned}] {Sentences.Of(now.Way)}");
        return before.Reached == now.Reached ? null : new($"  {now.Percent} percent, {Sentences.Of(now.Reached)}");
    }

    /// <summary>The same words as in 3.13, because scripts wait for them.</summary>
    private static string OfConnected(Snapshot now, ConnectionState.Connected connected)
    {
        var took = now.Attempts.IsDefaultOrEmpty ? "" : $" after {Seconds(connected.Since - now.Attempts[0].StartedAt)}";
        return $"Connected via {Sentences.Of(connected.Way)}{took}.  IP {connected.Exit?.Address.ToString() ?? "still being looked up"}   {Ports(now)}";
    }

    private static string Ports(Snapshot now) => now.Ports is { } ports
        ? $"SOCKS 127.0.0.1:{ports.Socks}" + (ports.Http is { } http ? $"   HTTP 127.0.0.1:{http}" : "")
        : "";

    private static string StateOf(ConnectionState state) => state switch
    {
        ConnectionState.Checking => "Checking whether data comes through Tor",
        ConnectionState.Reconnecting => "Connecting again",
        ConnectionState.NoInternet => "No internet, waiting for it",
        ConnectionState.Failed => "Not connected",
        _ => StatusWords.Of(state),
    };

    private static string ExitOf(Snapshot now) => (now.State as ConnectionState.Connected)?.Exit is { } exit ? $"{exit.Address}{(exit.Country is null ? "" : $" ({exit.Country})")}" : "--";

    private static string Seconds(TimeSpan time) => $"{Math.Max(0, time.TotalSeconds).ToString("0", CultureInfo.InvariantCulture)} s";

    private static string Duration(TimeSpan time) => $"{(long)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";

    private static string Bytes(long count)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        var (value, unit) = ((double)count, 0);
        for (; value >= 1000 && unit < units.Length - 1; unit++) value /= 1000;
        return $"{value.ToString(unit == 0 ? "0" : "0.0", CultureInfo.InvariantCulture)} {units[unit]}";
    }
}
