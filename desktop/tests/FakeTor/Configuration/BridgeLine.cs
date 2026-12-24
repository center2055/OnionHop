using System.Net;
using System.Net.Sockets;
using System.Text;

namespace FakeTor.Configuration;

internal sealed record BridgeLine(string? Transport, IPEndPoint Address, string? Fingerprint)
{
    private const int StandardPort = 443;

    /// <summary>Tor hands the settings to the transport as a SOCKS login, and that has room for 255 and 255 bytes (#93).</summary>
    private const int MostBytesOfSettings = 510;

    public static BridgeLine Read(string line, Action<string> warn)
    {
        var words = new Queue<string>(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        string? transport = TransportLine.IsName(words.Peek()) ? words.Dequeue() : null;
        if (words.Count == 0)
            throw Refused("Too few items to Bridge line.", warn);

        string address = words.Dequeue();
        if (!IPEndPoint.TryParse(address, out var end) || IsShortened(address, end))
            throw Refused($"Error parsing Bridge address '{address}'", warn);
        if (end.Port == 0)
            end.Port = StandardPort;

        // Without a transport all other words together are the fingerprint, so it may be written in groups of four.
        string? fingerprint = transport is null
            ? words.Count > 0 ? string.Concat(words) : null
            : words.TryPeek(out string? next) && !next.Contains('=', StringComparison.Ordinal) ? words.Dequeue() : null;
        if (fingerprint is { Length: not 40 })
            throw Refused("Key digest for Bridge is wrong length.", warn);
        if (fingerprint is not null && !RelayList.IsFingerprint(fingerprint))
            throw Refused("Unable to decode Bridge key digest.", warn);
        if (transport is not null && words.FirstOrDefault(word => word.IndexOf('=', StringComparison.Ordinal) < 1) is { } broken)
            throw Refused($"'{broken}' is not a k=v item.", warn);
        int size = words.Sum(word => Encoding.UTF8.GetByteCount(word) + word.Count(c => c is ';' or '\\')) + words.Count - 1;
        if (transport is not null && size > MostBytesOfSettings)
            throw Refused($"SOCKS arguments can't be more than {MostBytesOfSettings} bytes ({size}).", warn);
        return new(transport, end, fingerprint?.ToUpperInvariant());
    }

    /// <summary>.NET takes "192.0.2" and even a lone number for an address. Tor wants all four numbers.</summary>
    private static bool IsShortened(string text, IPEndPoint read) =>
        read.AddressFamily == AddressFamily.InterNetwork && !text.StartsWith(read.Address.ToString(), StringComparison.Ordinal);

    private static RefusedException Refused(string reason, Action<string> warn)
    {
        warn(reason);
        return new(Refusal.BadValue, "Bridge line did not parse. See logs for details.");
    }
}
