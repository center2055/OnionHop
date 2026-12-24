using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace FakeTor.Configuration;

/// <summary>One line such as "SocksPort 127.0.0.1:9050 IPv6Traffic". Port 0 stands for "auto".</summary>
internal sealed record PortLine(string Kind, string Text, EndPoint Address, IReadOnlyList<string> Flags)
{
    private const string SessionGroup = "SessionGroup=";
    private const string UnixPrefix = "unix:";

    private static readonly FrozenSet<string> KnownFlags = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        [
            "GroupWritable", "WorldWritable", "RelaxDirModeCheck", "IPv4Traffic", "IPv6Traffic", "OnionTrafficOnly", "PreferIPv6",
            "PreferIPv6Automap", "PreferSOCKSNoAuth", "CacheIPv4DNS", "CacheIPv6DNS", "CacheDNS", "UseIPv4Cache", "UseIPv6Cache", "UseDNSCache",
            "DNSRequest", "OnionTraffic", "ExtendedErrors", "IsolateClientAddr", "IsolateSOCKSAuth", "IsolateClientProtocol", "IsolateDestPort",
            "IsolateDestAddr", "KeepAliveIsolateSOCKSAuth",
        ]);

    /// <summary>Flags that move streams to other circuits in Tor and do nothing here. A test has to know that.</summary>
    private static readonly FrozenSet<string> WithoutEffect = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase,
        ["IsolateClientProtocol", "IsolateDestPort", "IsolateDestAddr", "KeepAliveIsolateSOCKSAuth"]);

    public bool Has(string flag) => Flags.Contains(flag, StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads all lines of one kind. A line "0" switches the port off.</summary>
    public static IReadOnlyList<PortLine> ReadAll(string kind, IReadOnlyList<string> lines, Action<string> warn)
    {
        var ports = lines.Where(line => line.Split(' ')[0] != "0").Select(line => Read(kind, line, warn)).ToList();
        if (ports.Count > 0 && ports.Count < lines.Count)
        {
            warn($"You specified a nonzero {kind}Port along with '{kind}Port 0' in the same configuration. Did you mean to disable {kind}Port or not?");
            throw Invalid(kind);
        }
        return [.. KeepHere(ports, warn)];
    }

    /// <summary>The words that Tor uses for the address. A path of a local socket is quoted in some places.</summary>
    public static string Show(EndPoint address) => address is UnixDomainSocketEndPoint ? UnixPrefix + address : address.ToString()!;

    private static PortLine Read(string kind, string line, Action<string> warn)
    {
        int end = line.IndexOf(' ', StringComparison.Ordinal) is >= 0 and var space ? space : line.Length;
        EndPoint address = line.StartsWith(UnixPrefix, StringComparison.Ordinal) ? ReadPath(kind, line, ref end, warn) : ReadAddress(kind, line[..end], warn);
        string[] flags = line[end..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (string flag in flags.Where(word => !IsKnownFlag(word)))
            warn($"Unrecognized {kind}Port option '{QuotedText.Write(flag)}'");
        foreach (string flag in flags.Where(word => WithoutEffect.Contains(word) || word.StartsWith(SessionGroup, StringComparison.OrdinalIgnoreCase)))
            warn($"FakeTor does not act on {flag}.");
        return new(kind, line, address, flags);
    }

    /// <summary>
    /// A test must not open a port to the network, so such a line gets its port on this computer. Sharing with the home network
    /// repeats the number of the first line with another address (#85). It is taken here, so that line gets a free one.
    /// </summary>
    private static IEnumerable<PortLine> KeepHere(List<PortLine> ports, Action<string> warn)
    {
        var taken = ports.Select(port => port.Address).ToHashSet();
        foreach (var port in ports)
        {
            if (port.Address is not IPEndPoint foreign || IPAddress.IsLoopback(foreign.Address))
            {
                yield return port;
                continue;
            }
            var here = new IPEndPoint(IPAddress.Loopback, foreign.Port);
            warn($"FakeTor listens only on this computer, not on {foreign.Address}.");
            yield return port with { Address = taken.Add(here) ? here : new IPEndPoint(IPAddress.Loopback, 0) };
        }
    }

    private static bool IsKnownFlag(string word) =>
        KnownFlags.Contains(word)
        || (word.StartsWith("No", StringComparison.OrdinalIgnoreCase) && KnownFlags.Contains(word[2..]))
        || word.StartsWith(SessionGroup, StringComparison.OrdinalIgnoreCase);

    /// <summary>The path of a local socket. In quotes it may have spaces, so the end of the address moves.</summary>
    private static UnixDomainSocketEndPoint ReadPath(string kind, string line, ref int end, Action<string> warn)
    {
        if (OperatingSystem.IsWindows())
        {
            warn("Unix sockets not supported on this system.");
            throw Invalid(kind);
        }
        string? path = line[UnixPrefix.Length..end];
        if (path.StartsWith('"'))
        {
            end = UnixPrefix.Length;
            path = QuotedText.Read(line, ref end);
        }
        if (!string.IsNullOrEmpty(path))
            return new(path);
        warn($"Invalid {kind}Port line with unparsable address");
        throw Invalid(kind);
    }

    private static IPEndPoint ReadAddress(string kind, string text, Action<string> warn)
    {
        if (text.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return new IPEndPoint(IPAddress.Loopback, 0);
        if (ushort.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ushort port))
            return new IPEndPoint(IPAddress.Loopback, port);

        bool auto = text.EndsWith(":auto", StringComparison.OrdinalIgnoreCase);
        string address = (auto ? text[..^5] : text).Replace("localhost", "127.0.0.1", StringComparison.OrdinalIgnoreCase);
        if (!IPEndPoint.TryParse(address, out var end))
        {
            warn(auto ? $"Invalid address '{QuotedText.Write(text)}' for {kind}Port" : $"Couldn't parse address {QuotedText.Write(text)} for {kind}Port");
            throw Invalid(kind);
        }
        if (!auto && end.Port == 0)
        {
            warn($"{kind}Port line has address but no port");
            throw Invalid(kind);
        }
        return end;
    }

    private static RefusedException Invalid(string kind) => new(Refusal.BadValue, $"Invalid {kind}Port configuration");
}
