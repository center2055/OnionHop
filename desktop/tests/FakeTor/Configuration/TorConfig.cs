using System.Globalization;
using System.Net;
using FakeTor.Scripts;

namespace FakeTor.Configuration;

/// <summary>Options that are more than one word, taken apart and checked in the same order as in Tor.</summary>
internal sealed record TorConfig(
    IReadOnlyList<PortLine> SocksPorts,
    IReadOnlyList<PortLine> ControlPorts,
    IReadOnlyList<BridgeLine> Bridges,
    IReadOnlyList<TransportLine> Transports,
    IReadOnlyList<HashedPassword> Passwords,
    int? Owner,
    LogLevel? LogLevel)
{
    private static readonly string[] PortsWithoutListener = ["HTTPTunnel", "DNS", "Trans", "NATD"];

    /// <summary>The first bridge if no line names a program for the transport of any bridge. Tor then never gets further.</summary>
    public BridgeLine? BridgeWithoutTransport => Bridges is [var first, ..] && !Bridges.Any(IsUsable) ? first : null;

    public static TorConfig Read(TorOptions options, Action<string> warn)
    {
        var logLevel = ReadLogLevel(options.All("Log"), warn);
        var socks = PortLine.ReadAll("Socks", options.All("SocksPort") is { Count: > 0 } lines ? lines : ["9050"], warn);
        foreach (string kind in PortsWithoutListener)
            if (PortLine.ReadAll(kind, options.All(kind + "Port"), warn).Count > 0)
                warn($"FakeTor does not open a {kind}Port.");
        var control = PortLine.ReadAll("Control", options.All("ControlPort"), warn);

        bool useBridges = options.IsOn("UseBridges");
        Refuse(useBridges && options["EntryNodes"] is not null, "You cannot set both UseBridges and EntryNodes.");
        CheckProxies(options);
        var passwords = options.All("HashedControlPassword").Select(HashedPassword.Read).ToList();
        var bridgeLines = options.All("Bridge");
        Refuse(useBridges && bridgeLines.Count == 0, "If you set UseBridges, you must specify at least one bridge.");
        var bridges = bridgeLines.Select(line => BridgeLine.Read(line, warn)).ToList();
        var transports = options.All("ClientTransportPlugin").Select(line => TransportLine.Read(line, warn)).ToList();
        return new(socks, control, useBridges ? bridges : [], transports, passwords, ReadOwner(options["__OwningControllerProcess"]), logLevel);
    }

    private bool IsUsable(BridgeLine bridge) => bridge.Transport is null || Transports.Any(line => line.Names.Contains(bridge.Transport));

    /// <summary>The lowest level that goes to standard output. Null if every Log line names another place.</summary>
    private static LogLevel? ReadLogLevel(IReadOnlyList<string> lines, Action<string> warn)
    {
        LogLevel? lowest = lines.Count == 0 ? Scripts.LogLevel.Notice : null;
        foreach (string line in lines)
        {
            string[] words = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            LogLevel? level = words[0].Split('-')[0].ToLowerInvariant() switch
            {
                "debug" or "info" or "notice" => Scripts.LogLevel.Notice,
                "warn" => Scripts.LogLevel.Warn,
                "err" => Scripts.LogLevel.Err,
                _ => null,
            };
            if (level is null)
            {
                warn($"Couldn't parse log levels in Log option 'Log {line}'");
                Refuse(true, "Failed to validate Log options. See logs for details.");
            }
            if (words.Length == 1 || words[1].Equals("stdout", StringComparison.OrdinalIgnoreCase))
                lowest = lowest is { } other && other < level ? other : level;
        }
        return lowest;
    }

    private static void CheckProxies(TorOptions options)
    {
        string[] names = ["HTTPSProxy", "Socks4Proxy", "Socks5Proxy"];
        foreach (string name in names)
            Refuse(options[name] is { } address && !IsAddress(address), $"{name} failed to parse or resolve. Please fix.");
        Refuse(names.Count(name => options[name] is not null) > 1,
            "You have configured more than one proxy type. (Socks4Proxy|Socks5Proxy|HTTPSProxy|TCPProxy)");
        Refuse(options["Socks5ProxyUsername"] is null != options["Socks5ProxyPassword"] is null,
            "Socks5ProxyPassword must be included with Socks5ProxyUsername.");
    }

    /// <summary>Tor asks the network for the address of a named proxy. FakeTor never does and takes every name.</summary>
    private static bool IsAddress(string text) =>
        IPEndPoint.TryParse(text, out _) || Uri.TryCreate("tcp://" + text, UriKind.Absolute, out var uri) && uri.PathAndQuery == "/";

    private static int? ReadOwner(string? text)
    {
        if (text is null)
            return null;
        // Tor allows more behind the number, separated by a space or a colon, and ignores it.
        string number = text.Split(' ', ':')[0];
        bool ok = int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id > 0;
        Refuse(!ok, "Bad OwningControllerProcess: invalid PID");
        return id;
    }

    private static void Refuse(bool condition, string message)
    {
        if (condition)
            throw new RefusedException(Refusal.BadValue, message);
    }
}
