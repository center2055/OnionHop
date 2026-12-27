using System.Globalization;
using System.Net;
using System.Net.Sockets;
using FakeTor.Configuration;
using FakeTor.Network;
using FakeTor.Scripts;

namespace FakeTor.Control;

/// <summary>The answers to GETINFO.</summary>
internal sealed class TorInfo(FakeTorProcess tor, ScriptPlayer player, Listeners listeners)
{
    private const string NoRelays = "No consensus available";

    /// <summary>The value, or Tor's words for a problem. Both are null if Tor does not know the key.</summary>
    public (string? Value, string? Problem) Get(string key) => key switch
    {
        "version" => (tor.Script.Version, null),
        "process/pid" => (Text(Environment.ProcessId), null),
        "status/bootstrap-phase" => (player.LastMessage, null),
        "status/circuit-established" => (Text(tor.Network.IsReady), null),
        "status/enough-dir-info" => (Text(player.HasEnoughDirInfo), null),
        "network-liveness" => (player.NetworkIsLive ? "up" : "down", null),
        "circuit-status" => (Lines(tor.Network.CircuitLines), null),
        "stream-status" => (Lines(tor.Network.StreamLines), null),
        "orconn-status" => (Lines(tor.Network.RelayLines), null),
        "traffic/read" => (Text(tor.Network.BytesRead), null),
        "traffic/written" => (Text(tor.Network.BytesWritten), null),
        "net/listeners/socks" => (Addresses("Socks"), null),
        "net/listeners/control" => (Addresses("Control"), null),
        "consensus/valid-after" => ListTime(TimeSpan.FromHours(-1)),
        "consensus/fresh-until" => ListTime(TimeSpan.Zero),
        "consensus/valid-until" => ListTime(TimeSpan.FromHours(2)),
        "ns/all" => player.ListTime is null ? (null, NoRelays) : (string.Concat(tor.Script.Relays.Select(Describe)), null),
        _ when key.StartsWith("ns/id/", StringComparison.Ordinal) => Relay(key["ns/id/".Length..]),
        _ when key.StartsWith("ip-to-country/", StringComparison.Ordinal) => Country(key["ip-to-country/".Length..]),
        _ => (null, null),
    };

    private (string?, string?) ListTime(TimeSpan fromNow) => player.ListTime is { } time
        ? ((time + fromNow).UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), null)
        : (null, NoRelays);

    private (string?, string?) Relay(string fingerprint)
    {
        if (!RelayList.IsFingerprint(fingerprint))
            return (null, "Data not decodeable as hex");
        if (player.ListTime is null)
            return ("", null);
        return (tor.Script.Relays.FirstOrDefault(relay => RelayList.Names(fingerprint, relay)) is { } found ? Describe(found) : null, null);
    }

    private (string?, string?) Country(string text)
    {
        // A lone number is an address for .NET but not for Tor.
        if (text.IndexOfAny(['.', ':']) < 0 || !IPAddress.TryParse(text, out _))
            return (null, "Invalid address family");
        return Countries.Find(text, tor.Options, tor.Script.Relays) is { } country ? (country, null) : (null, "GeoIP data not loaded");
    }

    private static string Describe(TorRelay relay)
    {
        string identity = Base64(Convert.FromHexString(relay.Fingerprint));
        string digest = Base64(new byte[20]);
        string v6 = relay.AddressV6 is { } address ? $"a [{address}]:{relay.Port}\n" : "";
        return $"r {relay.Nickname} {identity} {digest} 2038-01-01 00:00:00 {relay.Address} {relay.Port} 0\n"
            + v6
            + $"s {string.Join(' ', relay.Flags)}\n"
            + "w Bandwidth=1000\n";
    }

    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');

    private string Addresses(string kind) => string.Join(' ', listeners.Addresses(kind)
        .Select(address => address.AddressFamily == AddressFamily.Unix ? $"\"unix:{address}\"" : $"\"{address}\""));

    private static string Lines(IEnumerable<string> lines) => string.Join('\n', lines);

    private static string Text(bool value) => value ? "1" : "0";

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
