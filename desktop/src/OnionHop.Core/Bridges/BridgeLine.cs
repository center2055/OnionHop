using System.Collections.Immutable;
using System.Globalization;

namespace OnionHop.Core.Bridges;

/// <summary>
/// One checked bridge line. Only the validator makes one, a test watches over that. Two lines are equal if Tor would see
/// the same text.
/// </summary>
public sealed class BridgeLine : IEquatable<BridgeLine>
{
    internal BridgeLine(Transport transport, string host, int port, string? fingerprint, ImmutableArray<KeyValuePair<string, string>> args)
    {
        Transport = transport;
        Host = host;
        Port = port;
        Fingerprint = fingerprint;
        Args = args;
        Raw = Written();

        // The last guard before Tor's configuration, where a line break or one of these signs would begin another option.
        if (Raw.Any(c => c is < ' ' or > '~' or '#' or '\\' or '"')) throw new ArgumentException("A bridge line with a forbidden character.");
    }

    public Transport Transport { get; }

    /// <summary>Without brackets, also for IPv6.</summary>
    public string Host { get; }

    public int Port { get; }

    public string? Fingerprint { get; }

    public ImmutableArray<KeyValuePair<string, string>> Args { get; }

    /// <summary>The line for Tor, without the word "Bridge". Put together from the checked parts, never copied from the input.</summary>
    public string Raw { get; }

    /// <summary>Lists repeat a webtunnel bridge with other made-up addresses, so there the real address counts.</summary>
    public string Identity =>
        Transport == Transport.WebTunnel && Args.FirstOrDefault(arg => arg.Key == "url").Value is { } url
            ? $"{Fingerprint?.ToUpperInvariant()} {url}"
            : Raw;

    public bool Equals(BridgeLine? other) => other is not null && Raw == other.Raw;

    public override bool Equals(object? obj) => Equals(obj as BridgeLine);

    public override int GetHashCode() => Raw.GetHashCode(StringComparison.Ordinal);

    /// <summary>Safe for logs and reports: people post them in public, and censors read them there to find bridges (#98).</summary>
    public override string ToString() => $"{Transport} bridge";

    private string Written()
    {
        var host = Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]" : Host;
        string?[] start = [Transport.TorName(), string.Create(CultureInfo.InvariantCulture, $"{host}:{Port}"), Fingerprint];
        return string.Join(' ', start.OfType<string>().Concat(Args.Select(arg => $"{arg.Key}={arg.Value}")));
    }
}
